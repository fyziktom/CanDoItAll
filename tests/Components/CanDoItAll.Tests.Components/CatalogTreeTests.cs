using Bunit;
using CanDoItAll.AppComponents;
using CanDoItAll.Components.BaseLib;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class CatalogTreeTests : BunitContext {
    [Fact]
    public void Collapse_survives_a_filtered_read_and_keyboard_activation_uses_the_current_record() {
        Services.AddCanDoItAllBaseLib();
        JSInterop.Mode = JSRuntimeMode.Loose;
        var selection = new List<string>();
        var group = new TreeViewNode {
            Id = "active", Text = "Active", IsExpanded = true, IsSelectable = false,
            Children = [new() { Id = "first", Text = "First definition" }]
        };
        var cut = Render<CatalogTree>(parameters => parameters
            .Add(tree => tree.Items, [group])
            .Add(tree => tree.AriaLabel, "Definitions")
            .Add(tree => tree.EmptyText, "No matching definitions")
            .Add(tree => tree.OnSelect, selection.Add));

        cut.Find("button[aria-label='Collapse Active']").Click();
        cut.Render(parameters => parameters.Add(tree => tree.Items, []));
        Assert.Equal("No matching definitions", cut.Find("[role='status']").TextContent.Trim());

        var refreshed = group with { Children = [new() { Id = "second", Text = "Second definition" }] };
        cut.Render(parameters => parameters.Add(tree => tree.Items, [refreshed]));
        Assert.Equal("false", cut.Find("[role='treeitem']").GetAttribute("aria-expanded"));
        var tree = cut.Find("[role='tree']");
        tree.KeyDown("ArrowRight");
        tree.KeyDown("ArrowRight");
        tree.KeyDown("Enter");
        Assert.Equal(["second"], selection);
    }
}
