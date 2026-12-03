using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Processes.UI;

public abstract class ProcessStepFieldsBase : ComponentBase {
    [Parameter, EditorRequired] public ProcessStepEditorState State { get; set; } = default!;
    [Parameter] public EventCallback Changed { get; set; }

    protected Task Edit(Action change) {
        change();
        return Changed.InvokeAsync();
    }
}
