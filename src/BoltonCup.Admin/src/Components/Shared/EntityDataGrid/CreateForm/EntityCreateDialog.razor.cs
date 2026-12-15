using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace BoltonCup.Admin.Components.Shared;

/// <summary>
/// Creates one grid item through a top-down form. The fields are the grid's own columns: custom
/// columns render their edit template, and MudBlazor property columns get a text or number field.
/// </summary>
public partial class EntityCreateDialog<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>
    : ComponentBase, IDisposable
    where T : class
{
    MudForm _form = null!;
    CellContext<T> _cellContext = null!;
    List<FormField> _fields = [];
    bool _saving;

    [CascadingParameter]
    public IMudDialogInstance Dialog { get; set; } = null!;

    [Parameter]
    [EditorRequired]
    public EntityDataGrid<T> Grid { get; set; } = null!;

    [Parameter]
    [EditorRequired]
    public MudDataGrid<T> DataGrid { get; set; } = null!;

    [Parameter]
    [EditorRequired]
    public T Item { get; set; } = null!;

    protected override void OnInitialized()
    {
        _cellContext = new CellContext<T>(DataGrid, Item);
        _fields = DataGrid.RenderedColumns
            .Where(c => c.Editable)
            .Select(c => new FormField(c, PropertyColumnAccessor<T>.TryCreate(c)))
            .Where(f => f.Accessor is { IsString: true } or { IsNumber: true }
                        || f.Column is ICreateFormColumn)
            .ToList();
        Grid.DraftChanged += OnDraftChanged;
    }

    void OnDraftChanged() => InvokeAsync(StateHasChanged);

    void Cancel() => Dialog.Cancel();

    async Task CreateAsync()
    {
        if (_saving)
        {
            return;
        }

        _saving = true;
        try
        {
            await _form.Validate();
            if (_form.IsValid && await Grid.CreateItemAsync(Item))
            {
                Dialog.Close(DialogResult.Ok(Item));
            }
        }
        finally
        {
            _saving = false;
        }
    }

    public void Dispose() => Grid.DraftChanged -= OnDraftChanged;

    sealed record FormField(Column<T> Column, PropertyColumnAccessor<T>? Accessor);
}