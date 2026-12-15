using System.Linq.Expressions;
using System.Reflection;
using BoltonCup.Admin.Extensions;
using BoltonCup.Core;
using BoltonCup.Persistence.Data;
using BoltonCup.Application.Extensions;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using MudBlazor;

namespace BoltonCup.Admin.Components.Shared;

public partial class ForeignColumn<T, TEntity> : Column<T>, ICreateFormColumn
    where T : EntityBase
    where TEntity : EntityBase
{

    string? _entityName;
    Func<T, TEntity?>? _compiledExpression;
    List<TEntity> _options = [];
    bool _pendingRegistration = true;

    [CascadingParameter]
    public EntityDataGrid<T> ParentGrid { get; set; } = null!;

    [Inject]
    internal IDbContextFactory<BoltonCupDbContext> DbContextFactory { get; set; } = null!;

    [Parameter]
    [EditorRequired]
    public Expression<Func<T, TEntity?>> Property { get; set; } = null!;

    [Parameter]
    public Action<T, TEntity?>? PropertySetter { get; set; }

    [Parameter]
    public IEqualityComparer<TEntity?>? EqualityComparer { get; set; }

    [Parameter]
    public Func<TEntity, string?>? ImageSrcFunc { get; set; }

    [Parameter]
    public Func<T, Expression<Func<TEntity, bool>>>? Filter { get; set; }

    [Parameter]
    public Func<IQueryable<TEntity>, IQueryable<TEntity>>? Include { get; set; }

    [Parameter]
    public Expression<Func<TEntity, string?>>? SearchBy { get; set; }

    protected override Task OnInitializedAsync()
    {
        EditTemplate = EntityEditTemplate;
        if (Property.Body is MemberExpression memberExpr)
        {
            if (string.IsNullOrEmpty(Title))
            {
                Title = memberExpr.Member.Name;
            }

            _entityName = memberExpr.Member.Name;
        }

        return Task.CompletedTask;
    }

    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        if (_pendingRegistration)
        {
            ParentGrid.RegisterInclude(query => query.Include(Property));
            _pendingRegistration = false;
        }
    }

    public override string? PropertyName
        => _entityName;

    Variant FieldVariant(CellContext<T> context)
        => ParentGrid.IsDraft(context.Item)
            ? Variant.Outlined
            : Variant.Text;

    protected override object? CellContent(T item)
    {
        _compiledExpression ??= Property.Compile();
        return _compiledExpression(item);
    }

    protected override object? PropertyFunc(T item)
    {
        _compiledExpression ??= Property.Compile();
        return _compiledExpression(item);
    }

    protected override Type PropertyType
        => typeof(TEntity);

    protected override void SetProperty(object? item, object? value)
    {
        var expression = Property.Body;

        // Only MemberExpression is supported, MemberExpression access members like 'x.y' is accessing the member 'y'
        if (expression is not MemberExpression memberExpression)
        {
            return;
        }

        if (memberExpression.Member is not PropertyInfo propertyInfo)
        {
            return;
        }

        var rootItem = item;
        item = RecursiveGetSubProperties(memberExpression, item);
        if (value == null)
        {
            propertyInfo.SetValue(item, null);
        }
        else
        {
            var actualType = Nullable.GetUnderlyingType(propertyInfo.PropertyType) ?? PropertyType;
            propertyInfo.SetValue(item, Convert.ChangeType(value, actualType), null);
        }

        if (rootItem is T entity)
        {
            InvokeAsync(() => ParentGrid.NotifyItemChangedAsync(entity));
        }
    }

    object? RecursiveGetSubProperties(MemberExpression memberExpression, object? item)
    {
        if (memberExpression.Expression is not MemberExpression
            {
                Member: PropertyInfo propertyInfo
            } subMemberExpress)
        {
            return item;
        }

        var subObject = RecursiveGetSubProperties(subMemberExpress, item);
        return propertyInfo.GetValue(subObject)
               ?? throw new NullReferenceException($"Unable to get property value, value of '{propertyInfo.Name}' is null in '{Property}'");
    }


    async Task<IEnumerable<TEntity?>> SearchOptionsAsync(string? search, CellContext<T> context, CancellationToken token)
    {
        try
        {
            await using var dbContext = await DbContextFactory.CreateDbContextAsync(token);

            var dbSet = dbContext.Set<TEntity>().AsNoTracking();

            if (Include is not null)
            {
                dbSet = Include(dbSet);
            }

            if (Filter is not null)
            {
                dbSet = dbSet.Where(Filter(context.Item));
            }

            if (string.IsNullOrEmpty(search))
            {
                return await dbSet
                    .Order()
                    .ToListAsync(cancellationToken: token);
            }

            if (SearchBy is not null)
            {
                dbSet = dbSet.WhereContains(SearchBy, search);
            }

            var query = new Core.Queries.Base.QueryBase { Size = 10 };
            var result = await dbSet
                .Order()
                .ToPagedListAsync(
                    query: query,
                    cancellationToken: token
                );
            return result.Items;
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            throw;
        }
    }

    async Task LoadOptionsAsync(CellContext<T> context)
    {
        await using var dbContext = await DbContextFactory.CreateDbContextAsync();
        // Grabs all records of the target foreign entity type

        var dbSet = dbContext.Set<TEntity>().AsNoTracking();

        if (Include is not null)
        {
            dbSet = Include(dbSet);
        }

        if (Filter is not null)
        {
            dbSet = dbSet.Where(Filter(context.Item));
        }

        _options = await dbSet
            .Order()
            .ToListAsync();
        ParentGrid.NotifyDraftRender(context.Item);
    }

    async Task OnValueChangedAsync(T item, TEntity? newValue)
    {
        if (PropertySetter is not null)
        {
            PropertySetter(item, newValue);
        }
        else
        {
            var propertyInfo = (Property.Body as MemberExpression)?.Member as PropertyInfo;
            propertyInfo?.SetValue(item, newValue);
        }
        await ParentGrid.NotifyItemChangedAsync(item);
    }
}