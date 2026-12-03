using CanDoItAll.Modules.AgentFramework.Pages.Navigation;
using Microsoft.AspNetCore.Components;
using CanDoItAll.AppComponents.Navigation;

namespace CanDoItAll.Modules.AgentFramework.Pages;

public partial class WorkflowsPage {
    [Parameter] public Guid? DefinitionRouteId { get; set; }
    private WorkflowsUrlCodec boundCodec = WorkflowsUrlCodec.Instance;

    private bool IsDefinitionWorkspace => boundCodec.IsWorkspace;

    private void BindLocation() {
        var path = "/" + UrlLocation.Split(Navigation.ToBaseRelativePath(Navigation.Uri)).Path;
        var next = WorkflowsUrlCodec.ForPath(path) ?? WorkflowsUrlCodec.Instance;
        if (url is not null && boundCodec.DefinitionId == next.DefinitionId && boundCodec.IsNewDraft == next.IsNewDraft) {
            return;
        }
        boundCodec = next;
        url = new(Navigation, boundCodec, NavigationHistory, typeof(WorkflowsPage));
    }

    private bool MoveLegacyWorkspace() {
        if (IsDefinitionWorkspace) {
            return false;
        }
        var legacy = WorkflowsUrlCodec.Instance.Read(Navigation.Uri);
        if (WorkflowsUrlCodec.ForLegacyWorkspace(legacy) is not { } destination) {
            return false;
        }
        var parts = UrlLocation.Split(Navigation.Uri);
        Navigation.NavigateTo(UrlLocation.Compose(destination.CanonicalPath + parts.Query + parts.Fragment, destination, legacy), replace: true);
        return true;
    }

    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.TabKey)] public string? TabQuery { get; set; }
    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.ProjectKey)] public string? ProjectIdQuery { get; set; }
    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.WorkflowKey)] public string? WorkflowIdQuery { get; set; }
    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.RunKey)] public string? RunIdQuery { get; set; }
    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.DialogKey)] public string? DialogQuery { get; set; }
    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.SearchKey)] public string? SearchQuery { get; set; }
    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.StatusKey)] public string? StatusQuery { get; set; }
    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.BackendKey)] public string? BackendQuery { get; set; }
    [SupplyParameterFromQuery(Name = WorkflowsUrlCodec.CatalogPageKey)] public string? CatalogPageQuery { get; set; }
}
