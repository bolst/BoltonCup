using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using BoltonCup.Admin.Extensions;
using BoltonCup.Admin.Services;
using BoltonCup.Core.Queries.Base;
using BoltonCup.Persistence.Data;
using BoltonCup.Application.Extensions;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using MudBlazor;
using MudBlazor.State;
using MudBlazor.Utilities;
using System.Linq.Dynamic.Core;

namespace BoltonCup.Admin.Components.Shared;

[CascadingTypeParameter(nameof(T))]
public partial class EntityDataGrid<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>
    : ComponentBaseWithState, IDisposable
    where T : class
{
    readonly CancellationTokenSource _cts;
    readonly string _itemChangedStyle = new StyleBuilder()
        .AddStyle("background-color", "var(--mud-palette-dark-lighten)")
        .AddStyle("background-image", "linear-gradient(135deg, hsla(0, 0%, 100%, 0.05) 25%, transparent 0, transparent 50%, hsla(0, 0%, 100%, 0.05) 0, hsla(0, 0%, 100%, 0.05) 75%, transparent 0, transparent)")
        .AddStyle("background-size", "20px 20px")
        .Build();
    const string _height = "calc(100vh - 64px - 64px - var(--mud-appbar-height))";
    const string _noPagerHeight = "calc(100vh - 64px - var(--mud-appbar-height))";
    readonly int[] _pageSizeOptions = [15, 50, 100, 500];
    readonly ChangeTracker<T> _changeTracker;
    MudDataGrid<T> _dataGrid = null!;
    string? _search;
    readonly ParameterState<string?> _searchState;
    readonly ParameterState<HashSet<T>> _selectedItemsState;

    readonly List<Func<IQueryable<T>, IQueryable<T>>> _includeQueries = [];

    // MudDataGrid stores whatever a load returns, even a load it cancelled that finishes after a newer one.
    GridData<T> _lastGridData = new GridData<T>();

    // The item open in the create dialog. Column edits to it re-render the dialog instead of being tracked.
    T? _draftItem;

    // Work that needs the draft's database id, such as committing an uploaded image. Keyed by the
    // column that queued it, so a later upload replaces an earlier one.
    readonly Dictionary<object, Func<T, Task>> _afterDraftCreated = [];

    public EntityDataGrid()
    {
        _cts = new CancellationTokenSource();
        _changeTracker = new ChangeTracker<T>(Comparer);
        Selection = new HashSet<T>(Comparer);
        SelectedItems = new HashSet<T>(Comparer);
        using var registerScope = CreateRegisterScope();
        _searchState = registerScope.RegisterParameter<string?>(nameof(Search))
            .WithParameter(() => Search)
            .WithEventCallback(() => SearchChanged)
            .WithChangeHandler(OnSearchChange);
        _selectedItemsState = registerScope.RegisterParameter<HashSet<T>>(nameof(SelectedItems))
            .WithParameter(() => SelectedItems)
            .WithEventCallback(() => SelectedItemsChanged)
            .WithChangeHandler(OnSelectedItemsChanged);
    }

    [Inject]
    internal IDbContextFactory<BoltonCupDbContext> DbContextFactory { get; set; } = null!;

    [Inject]
    internal TournamentStateService TournamentState { get; set; } = null!;

    [Inject]
    internal ISnackbar Snackbar { get; set; } = null!;

    [Inject]
    internal ILogger<EntityDataGrid<T>> Logger { get; set; } = null!;

    [Inject]
    internal IDialogService DialogService { get; set; } = null!;

    /// <summary>Raised when a column edits the item open in the create dialog.</summary>
    public event Action? DraftChanged;

    protected override void OnInitialized()
    {
        base.OnInitialized();
        TournamentState.Changed += OnTournamentChanged;
    }

    void OnTournamentChanged()
    {
        if (TournamentFilter is null)
        {
            return;
        }

        _ = InvokeAsync(async () => await _dataGrid.ReloadServerData());
    }

    [Parameter]
    public RenderFragment? Columns { get; set; }

    [Parameter]
    public RenderFragment? ActionMenu { get; set; }

    [Parameter]
    public RenderFragment? ToolbarContent { get; set; }

    [Parameter]
    public RenderFragment<CellContext<T>>? ChildRowContent { get; set; }

    [Parameter]
    public EventCallback<ChangeTracker<T>> OnSave { get; set; }

    [Parameter]
    public EventCallback<ChangeTracker<T>> OnRevert { get; set; }

    [Parameter]
    public string? Search { get; set; }

    [Parameter]
    public EventCallback<string?> SearchChanged { get; set; }

    [Parameter]
    public HashSet<T> SelectedItems { get; set; }

    [Parameter]
    public EventCallback<HashSet<T>> SelectedItemsChanged { get; set; }

    [Parameter]
    public HashSet<T> Selection { get; set; }

    [Parameter]
    public IEqualityComparer<T> Comparer { get; set; } = EqualityComparer<T>.Default;

    [Parameter]
    public ResizeMode ColumnResizeMode { get; set; } = ResizeMode.Container;

    [Parameter]
    public bool HidePagerContent { get; set; }

    [Parameter]
    public bool Selectable { get; set; } = true;

    [Parameter]
    public Func<Task<T?>>? NewItemFunc { get; set; }

    /// <summary>
    /// When set, the add button opens a dialog with a form built from the grid's columns, and Create
    /// saves the new item at once, instead of adding an empty row to fill in and save later.
    /// </summary>
    [Parameter]
    public bool CreateWithForm { get; set; }

    [Parameter]
    public Expression<Func<T, string?>>? SearchBy { get; set; }

    [Parameter]
    public bool ReadOnly { get; set; }

    [Parameter]
    public Func<CancellationToken, Task<DbContext>>? DbContextFunc { get; set; }

    [Parameter]
    public Func<IQueryable<T>, IQueryable<T>>? Include { get; set; }

    [Parameter]
    public Expression<Func<T, bool>>? Filter { get; set; }

    /// <summary>
    /// When set, the grid scopes to the app-wide current tournament: given the current
    /// tournament id it returns a predicate the query is filtered by, and the grid reloads
    /// automatically whenever the current tournament changes.
    /// </summary>
    [Parameter]
    public Func<int, Expression<Func<T, bool>>>? TournamentFilter { get; set; }

    [Parameter]
    public bool NoDeleting { get; set; }

    [Parameter]
    public string? Height { get; set; }

    [Parameter]
    public EventCallback<DbContext> OnServerReload { get; set; }

    public async Task NotifyItemChangedAsync(T item)
    {
        if (_dataGrid.CommittedItemChanges is not null)
        {
            await _dataGrid.CommittedItemChanges.Invoke(item);
            await InvokeAsync(StateHasChanged);
        }
    }

    async Task<DbContext> CreateDbContext(CancellationToken cancellationToken = default)
    {
        if (DbContextFunc is not null)
        {
            return await DbContextFunc(cancellationToken);
        }

        return await DbContextFactory.CreateDbContextAsync(cancellationToken);
    }

    async Task<GridData<T>> ServerFuncWrapper(GridState<T> state, CancellationToken cancellationToken)
    {
        Selection.Clear();
        await SetSelectedItemsAsync(Selection);

        try
        {
            await using var dbContext = await CreateDbContext(cancellationToken);
            var dbSet = dbContext
                .Set<T>()
                .AsNoTracking();

            if (Include is not null)
            {
                dbSet = Include(dbSet);
            }

            dbSet = _includeQueries.Aggregate(dbSet,
                (current, query) => query(current).AsNoTracking()
            );

            if (Filter is not null)
            {
                dbSet = dbSet.Where(Filter);
            }

            if (TournamentFilter is not null)
            {
                var current = await TournamentState.GetCurrentAsync(cancellationToken);
                if (current is not null)
                {
                    dbSet = dbSet.Where(TournamentFilter(current.Id));
                }
            }

            if (SearchBy is not null)
            {
                dbSet = dbSet.WhereContains(SearchBy, _search);
            }

            var sortExpression = string.Join(", ", state.SortDefinitions.Select(d => $"{d.SortBy} {(d.Descending ? "desc" : "asc")}"));
            if (!string.IsNullOrEmpty(sortExpression))
            {
                dbSet = dbSet.OrderBy(sortExpression);
            }

            var query = new QueryBase
            {
                Page = state.Page + 1,
                Size = state.PageSize,
            };

            var data = await dbSet
                .ToPagedListAsync(query, cancellationToken);
            // Rows with pending edits keep showing the edited instance, so a reload never hides what Save will write.
            var items = _changeTracker.NewItems.Concat(data.Items.Select(
                item => _changeTracker.EditItems.TryGetValue(item, out var pending)
                    ? pending
                    : item));

            await OnServerReload.InvokeAsync(dbContext);

            _lastGridData = new GridData<T>
            {
                Items = items,
                TotalItems = data.Total,
            };
            return _lastGridData;
        }
        catch (Exception e)
        when (e is OperationCanceledException or ObjectDisposedException)
        {
            // Returning the newest completed result keeps a cancelled load from blanking the grid.
            return _lastGridData;
        }
    }

    Task OnSearchChange(ParameterChangedEventArgs<string?> args)
    {
        _search = args.Value;
        return _dataGrid.ReloadServerData();
    }

    void OnSelectedItemsChanged(ParameterChangedEventArgs<HashSet<T>> args)
    {
        Selection.Clear();
        Selection.UnionWith(args.Value);
    }

    Task SetSelectedItemsAsync(HashSet<T>? items)
    {
        items ??= new HashSet<T>(Comparer);
        Selection.Clear();
        Selection.UnionWith(items);
        return _selectedItemsState.SetValueAsync(new HashSet<T>(items, Comparer));
    }

    async Task SetSearchAsync(string search)
    {
        if (search.Equals(_search, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _search = search;
        await _dataGrid.ReloadServerData();
        await _searchState.SetValueAsync(search);
    }

    Task<DataGridEditFormAction> OnItemEdited(T item)
    {
        if (IsDraft(item))
        {
            NotifyDraftRender(item);
            return Task.FromResult(DataGridEditFormAction.Close);
        }

        _changeTracker.TrackEdit(item);
        return Task.FromResult(DataGridEditFormAction.Close);
    }

    public async Task SaveChangesAsync()
    {
        if (ReadOnly)
        {
            return;
        }

        if (await TryPersistAsync(_changeTracker))
        {
            await _dataGrid.ReloadServerData();
        }
    }

    /// <summary>
    /// Saves one new item on its own, leaving the grid's pending changes unsaved. Returns false and
    /// shows an error when the save fails.
    /// </summary>
    public async Task<bool> CreateItemAsync(T item)
    {
        if (ReadOnly)
        {
            return false;
        }

        var tracker = new ChangeTracker<T>(Comparer);
        tracker.TrackNew(item);
        if (!await TryPersistAsync(tracker))
        {
            return false;
        }

        await RunAfterCreatedAsync(item);
        await _dataGrid.ReloadServerData();
        return true;
    }

    // The item is already saved, so a failed step is reported but does not fail the create.
    async Task RunAfterCreatedAsync(T item)
    {
        foreach (var step in _afterDraftCreated.Values)
        {
            try
            {
                await step(item);
            }
            catch (Exception e)
            {
                Logger.LogError(e, "A step after creating {EntityType} failed", typeof(T).Name);
                Snackbar.Add("The item was created, but part of it could not be saved. Check it in the grid.", Severity.Warning);
            }
        }
    }

    async Task<bool> TryPersistAsync(ChangeTracker<T> tracker)
    {
        try
        {
            await PersistAsync(tracker);
        }
        catch (DbUpdateException e) when (IsUniqueViolation(e))
        {
            // Another writer took a unique value between OnSave and commit. OnSave re-derives
            // anything it computes (slugs, for one), so a single retry resolves the common race.
            try
            {
                await PersistAsync(tracker);
            }
            catch (DbUpdateException retry) when (IsUniqueViolation(retry))
            {
                Logger.LogWarning(retry, "Save hit a unique constraint twice; pending changes kept for the user");
                Snackbar.Add("A value must be unique and is already in use. Adjust it and save again.", Severity.Error);
                return false;
            }
        }
        catch (DbUpdateException e)
        {
            Logger.LogError(e, "Failed to save grid changes for {EntityType}", typeof(T).Name);
            Snackbar.Add("Changes could not be saved.", Severity.Error);
            return false;
        }

        return true;
    }

    async Task PersistAsync(ChangeTracker<T> tracker)
    {
        await using var dbContext = await CreateDbContext();
        await OnSave.InvokeAsync(tracker);
        await tracker.SaveChangesAsync(dbContext);
    }

    static bool IsUniqueViolation(DbUpdateException e) => e.InnerException is PostgresException { SqlState: "23505" };

    public async Task RevertChangesAsync()
    {
        await OnRevert.InvokeAsync(_changeTracker);
        _changeTracker.Clear();
        await _dataGrid.ReloadServerData();
    }

    public async Task DeleteSelectedItems()
    {
        if (ReadOnly)
        {
            return;
        }

        _changeTracker.TrackDeletes(Selection);
        Selection.Clear();
        await SetSelectedItemsAsync(Selection);
    }

    public async Task AddNewItem()
    {
        if (NewItemFunc is null || ReadOnly)
        {
            return;
        }

        var newItem = await NewItemFunc();
        if (newItem is null)
        {
            return;
        }

        if (CreateWithForm)
        {
            await OpenCreateDialogAsync(newItem);
            return;
        }

        AddNewItem(newItem);
    }

    async Task OpenCreateDialogAsync(T item)
    {
        _draftItem = item;
        try
        {
            var dialog = await DialogService.ShowAsync<EntityCreateDialog<T>>(
                "New item",
                new DialogParameters<EntityCreateDialog<T>>
                {
                    { x => x.Grid, this },
                    { x => x.DataGrid, _dataGrid },
                    { x => x.Item, item },
                },
                new DialogOptions
                {
                    MaxWidth = MaxWidth.Small,
                    FullWidth = true,
                });
            await dialog.Result;
        }
        finally
        {
            _draftItem = null;
            _afterDraftCreated.Clear();
        }
    }

    /// <summary>Rows edited in the grid but not yet saved. Each is the row object as it was when edited.</summary>
    public IReadOnlyCollection<T> PendingEdits => _changeTracker.EditItems;

    /// <summary>Drops pending edits and deletes for matching rows, such as rows another action removed.</summary>
    public void DiscardPendingChanges(Predicate<T> match) => _changeTracker.Discard(match);

    /// <summary>
    /// Re-renders the create dialog when <paramref name="item"/> is its item. Columns call this after
    /// changing what their edit template shows without changing the item, such as loading options.
    /// </summary>
    public void NotifyDraftRender(T item)
    {
        if (IsDraft(item))
        {
            DraftChanged?.Invoke();
        }
    }

    /// <summary>True when <paramref name="item"/> is open in the create dialog and not yet saved.</summary>
    public bool IsDraft(T item) => _draftItem is not null && ReferenceEquals(item, _draftItem);

    /// <summary>
    /// Queues work that needs the draft's database id; it runs once Create has saved the draft. A
    /// later call with the same <paramref name="owner"/> replaces the earlier one.
    /// </summary>
    public void RunAfterDraftCreated(object owner, Func<T, Task> step) => _afterDraftCreated[owner] = step;

    public void AddNewItem(T item) => _changeTracker.TrackNew(item);

    public void AddNewItems(IEnumerable<T> items) => _changeTracker.TrackNewRange(items);

    public void RegisterInclude(Func<IQueryable<T>, IQueryable<T>> includeQuery) => _includeQueries.Add(includeQuery);

    public Task ReloadAsync()
        => _dataGrid.ReloadServerData();

    public Task ExtendSortAsync(string field, SortDirection direction, Func<T, object?> sortFunc)
        => _dataGrid.ExtendSortAsync(field, direction, sortFunc);

    string RowStyleFunc(T item, int row)
    {
        if (_changeTracker.DeleteItems.Contains(item))
        {
            return "background-color: #FF000055";
        }

        if (_changeTracker.EditItems.Contains(item))
        {
            return _itemChangedStyle;
        }

        if (_changeTracker.NewItems.Contains(item))
        {
            return "background-color: #88FFAA55";
        }

        return string.Empty;
    }

    string GetHeight()
    {
        if (!string.IsNullOrEmpty(Height))
        {
            return Height;
        }

        return HidePagerContent ? _noPagerHeight : _height;
    }

    public void Dispose()
    {
        TournamentState.Changed -= OnTournamentChanged;
        _cts.Cancel();
        _cts.Dispose();
    }

}