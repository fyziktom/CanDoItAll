namespace CanDoItAll.AgentFramework.Core;

public static class ToolContractCatalog
{
    public const string WorkspaceListDirectory = "workspace_list_directory";
    public const string WorkspaceListFiles = "workspace_list_files";
    public const string WorkspaceSearch = "workspace_search";
    public const string WorkspaceReadFile = "workspace_read_file";
    public const string WorkspaceStatPath = "workspace_stat_path";
    public const string WorkspaceHashPath = "workspace_hash_path";
    public const string WorkspaceCreateDirectory = "workspace_create_directory";
    public const string WorkspaceWriteFile = "workspace_write_file";
    public const string WorkspaceAppendFile = "workspace_append_file";
    public const string WorkspaceCopyPath = "workspace_copy_path";
    public const string WorkspaceMovePath = "workspace_move_path";
    public const string WorkspaceDeletePath = "workspace_delete_path";
    public const string WorkspaceZipPath = "workspace_zip_path";
    public const string WorkspaceUnzipArchive = "workspace_unzip_archive";
    public const string WorkspaceDiffText = "workspace_diff_text";
    public const string WorkspaceDotNetNew = "workspace_dotnet_new";
    public const string WorkspaceDotNetRestore = "workspace_dotnet_restore";
    public const string WorkspaceDotNetBuild = "workspace_dotnet_build";
    public const string WorkspaceDotNetTest = "workspace_dotnet_test";
    public const string WorkspaceDotNetPublish = "workspace_dotnet_publish";
    public const string WorkspaceStaticServe = "workspace_static_serve";
    public const string WorkspaceDotNetRun = "workspace_dotnet_run";
    public const string WorkspaceDotNetStop = "workspace_dotnet_stop";
    public const string WorkspacePowerShellRunScript = "workspace_pwsh_run_script";
    public const string WorkspacePythonRunFile = "workspace_python_run_file";
    public const string WorkspaceInspectImage = "workspace_inspect_image";
    public const string WorkspaceAnalyzeImage = "workspace_analyze_image";
    public const string WorkspaceAnalyzeImages = "workspace_analyze_images";
    public const string WorkspaceInspectPresentation = "workspace_inspect_presentation";
    public const string WorkspaceWritePresentation = "workspace_write_presentation";
    public const string WorkspaceInspectSpreadsheet = "workspace_inspect_spreadsheet";
    public const string WorkspaceSpreadsheetSummary = "workspace_spreadsheet_summary";
    public const string WorkspaceReadSpreadsheetCell = "workspace_read_spreadsheet_cell";
    public const string WorkspaceReadSpreadsheetRange = "workspace_read_spreadsheet_range";
    public const string WorkspaceWriteSpreadsheet = "workspace_write_spreadsheet";
    public const string WorkspaceSpreadsheetFunctionCatalog = "workspace_spreadsheet_function_catalog";
    public const string WorkspaceConvertDocument = "workspace_convert_document";
    public const string WorkspaceCommandRun = "workspace_command_run";
    public const string WorkspaceExecutionBoundary = "workspace_execution_boundary";
    public const string WorkspaceGitDiff = "workspace_git_diff";
    public const string WorkspaceGitStatus = "workspace_git_status";
    public const string WorkspaceGitLog = "workspace_git_log";
    public const string WorkspaceGitShow = "workspace_git_show";
    public const string WorkspaceGitAdd = "workspace_git_add";
    public const string WorkspaceGitUnstage = "workspace_git_unstage";
    public const string WorkspaceGitCommit = "workspace_git_commit";
    public const string WorkspaceGitBranchCreate = "workspace_git_branch_create";
    public const string WorkspaceGitSwitch = "workspace_git_switch";
    public const string LocalMcpLaunch = "local_mcp_launch";

    public const string ProviderHealth = "provider_health";
    public const string AgentPackageExport = "agent_package_export";

    public const string BrowserNavigate = "browser_navigate";
    public const string BrowserResize = "browser_resize";
    public const string BrowserClose = "browser_close";
    public const string BrowserHover = "browser_hover";
    public const string BrowserConsoleMessages = "browser_console_messages";
    public const string BrowserEvaluate = "browser_evaluate";
    public const string BrowserNetworkRequests = "browser_network_requests";
    public const string BrowserSnapshot = "browser_snapshot";
    public const string BrowserTakeScreenshot = "browser_take_screenshot";
    public const string BrowserClick = "browser_click";
    public const string BrowserFillForm = "browser_fill_form";
    public const string BrowserSelectOption = "browser_select_option";
    public const string BrowserPressKey = "browser_press_key";
    public const string BrowserType = "browser_type";
    public const string BrowserDrag = "browser_drag";
    public const string BrowserWaitFor = "browser_wait_for";


    public static IReadOnlyList<string> WorkspaceToolNames { get; } =
    [
        WorkspaceListDirectory,
        WorkspaceListFiles,
        WorkspaceSearch,
        WorkspaceReadFile,
        WorkspaceStatPath,
        WorkspaceHashPath,
        WorkspaceCreateDirectory,
        WorkspaceWriteFile,
        WorkspaceAppendFile,
        WorkspaceCopyPath,
        WorkspaceMovePath,
        WorkspaceDeletePath,
        WorkspaceZipPath,
        WorkspaceUnzipArchive,
        WorkspaceDiffText,
        WorkspaceDotNetNew,
        WorkspaceDotNetRestore,
        WorkspaceDotNetBuild,
        WorkspaceDotNetTest,
        WorkspaceDotNetRun,
        WorkspaceDotNetStop,
        WorkspacePowerShellRunScript,
        WorkspacePythonRunFile,
        WorkspaceInspectImage,
        WorkspaceAnalyzeImage,
        WorkspaceAnalyzeImages,
        WorkspaceInspectPresentation,
        WorkspaceWritePresentation,
        WorkspaceInspectSpreadsheet,
        WorkspaceSpreadsheetSummary,
        WorkspaceReadSpreadsheetCell,
        WorkspaceReadSpreadsheetRange,
        WorkspaceWriteSpreadsheet,
        WorkspaceSpreadsheetFunctionCatalog,
        WorkspaceConvertDocument,
        WorkspaceCommandRun,
        WorkspaceExecutionBoundary,
        WorkspaceGitDiff,
        WorkspaceGitStatus,
        WorkspaceGitLog,
        WorkspaceGitShow,
        WorkspaceGitAdd,
        WorkspaceGitUnstage,
        WorkspaceGitCommit,
        WorkspaceGitBranchCreate,
        WorkspaceGitSwitch,
        LocalMcpLaunch
    ];

    public static IReadOnlyList<string> BrowserToolNames { get; } =
    [
        BrowserNavigate,
        BrowserResize,
        BrowserClose,
        BrowserHover,
        BrowserConsoleMessages,
        BrowserEvaluate,
        BrowserNetworkRequests,
        BrowserSnapshot,
        BrowserTakeScreenshot,
        BrowserClick,
        BrowserFillForm,
        BrowserSelectOption,
        BrowserPressKey,
        BrowserType,
        BrowserDrag,
        BrowserWaitFor
    ];

    public static IReadOnlyList<string> RuntimeUtilityToolNames { get; } =
    [
        ProviderHealth,
        AgentPackageExport
    ];


    public static IReadOnlyList<string> BrowserEvidenceToolNames { get; } =
    [
        BrowserConsoleMessages,
        BrowserEvaluate,
        BrowserNetworkRequests,
        BrowserSnapshot,
        BrowserTakeScreenshot
    ];

    public static IReadOnlyList<string> FinalizerToolNames { get; } =
    [
        AgentFinalizerPolicies.SubmitProcessStepOutcomeToolName,
        AgentFinalizerPolicies.SubmitCodeReviewResultToolName,
        AgentFinalizerPolicies.SubmitArchitectureReviewResultToolName,
        AgentFinalizerPolicies.SubmitImplementationPlanToolName,
        AgentFinalizerPolicies.SubmitTestPlanToolName,
        AgentFinalizerPolicies.SubmitToolExecutionDecisionToolName,
        AgentFinalizerPolicies.SubmitProcessStatePatchToolName,
        AgentFinalizerPolicies.SubmitHumanEscalationRequestToolName
    ];

    public static IReadOnlyList<string> RepresentativeBrowserInteractionToolNames { get; } =
    [
        BrowserClick,
        BrowserFillForm,
        BrowserSelectOption,
        BrowserPressKey,
        BrowserType,
        BrowserDrag,
        BrowserEvaluate,
        BrowserWaitFor
    ];

    public static IReadOnlyList<string> DotNetValidationToolNames { get; } =
    [
        WorkspaceDotNetRestore,
        WorkspaceDotNetBuild,
        WorkspaceDotNetTest
    ];

    /// <summary>
    /// Workspace tools supplied by the published-output validation provider rather than the configured workspace tools.
    /// </summary>
    public static IReadOnlyList<string> PublishedOutputValidationToolNames { get; } =
    [
        WorkspaceDotNetPublish,
        WorkspaceStaticServe
    ];

    public static IReadOnlyList<string> KnownToolNames { get; } =
    [
        .. WorkspaceToolNames,
        .. PublishedOutputValidationToolNames,
        .. BrowserToolNames,
        .. RuntimeUtilityToolNames,
        .. FinalizerToolNames,
        AgentToolInvocationPolicyMetadata.LoadSkill,
        AgentToolInvocationPolicyMetadata.ReadSkillResource,
        AgentToolInvocationPolicyMetadata.RunSkillScript,
    ];

    public static bool IsKnownToolName(string? toolName)
        => Contains(KnownToolNames, toolName);

    public static bool IsBrowserEvidenceToolName(string? toolName)
        => Contains(BrowserEvidenceToolNames, toolName);

    public static bool IsRepresentativeBrowserInteractionToolName(string? toolName)
        => Contains(RepresentativeBrowserInteractionToolNames, toolName);

    public static string NormalizeToolName(string? toolName)
        => string.IsNullOrWhiteSpace(toolName)
            ? string.Empty
            : toolName.Replace('-', '_').Trim().ToLowerInvariant();

    private static bool Contains(IReadOnlyList<string> values, string? value)
        => !string.IsNullOrWhiteSpace(value) &&
           values.Contains(NormalizeToolName(value), StringComparer.Ordinal);
}
