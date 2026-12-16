using System.ComponentModel;

namespace CanDoItAll.SharedKernel;

[Description("Identifies the project and its lifetime to which the server attributes execution costs.")]
public sealed record ProjectCostScope(
    [property: Description("Identifier of the project selected for cost reporting.")] Guid ProjectId,
    [property: Description("Identifier of this project lifetime, so a recreated project does not inherit earlier charges.")] Guid LifetimeId);
