namespace DCMS.Application.Features.Treatment;

// A sample plan row is generic: no date, teeth, dentist or assistant; those are set on the patient's sheet after applying it.
public sealed record ItemPlanRowDto(Guid Id, int Position, int ServiceId, string ServiceName, int? EstimatedMinutes, string? Note, long CostVnd);
public sealed record ItemPlanDto(Guid Id, int BranchId, string Name, int Version, int ItemCount,
    long TotalCostVnd, IReadOnlyList<ItemPlanRowDto> Items);
public sealed record ItemPlanListDto(Guid Id, int BranchId, string Name, int Version, int ItemCount, long TotalCostVnd);
public sealed record ItemPlanPage(IReadOnlyList<ItemPlanListDto> Items, int Total, int Page, int PageSize);
public sealed record ItemPlanCreate(int BranchId, string Name, Guid RequestKey);
public sealed record ItemPlanRename(string Name, int ExpectedVersion, Guid RequestKey);
public sealed record ItemPlanDelete(int ExpectedVersion, Guid RequestKey);
public sealed record ItemPlanDeleted(Guid Id, int Version, bool Deleted);
public sealed record ItemPlanRowInput(int ServiceId, int? EstimatedMinutes, string? Note, decimal CostVnd, int ExpectedVersion, Guid RequestKey);
public sealed record ItemPlanServiceOption(int Id, string Name, long? ReferenceUnitPriceVnd);
public sealed record ItemPlanOptions(IReadOnlyList<ItemPlanServiceOption> Services);
public interface IItemPlanService
{
    Task<ItemPlanPage> ListAsync(int actor, int branchId, string? keyword, int page, int pageSize, CancellationToken ct);
    Task<ItemPlanOptions> OptionsAsync(int actor, int branchId, CancellationToken ct);
    Task<ItemPlanDto> GetAsync(int actor, Guid id, CancellationToken ct);
    Task<ItemPlanDto> CreateAsync(int actor, ItemPlanCreate command, CancellationToken ct);
    Task<ItemPlanDto> RenameAsync(int actor, Guid id, ItemPlanRename command, CancellationToken ct);
    Task<ItemPlanDeleted> DeleteAsync(int actor, Guid id, ItemPlanDelete command, CancellationToken ct);
    Task<ItemPlanDto> SaveRowAsync(int actor, Guid id, Guid? rowId, ItemPlanRowInput command, CancellationToken ct);
    Task<ItemPlanDto> DeleteRowAsync(int actor, Guid id, Guid rowId, ItemPlanDelete command, CancellationToken ct);
}
