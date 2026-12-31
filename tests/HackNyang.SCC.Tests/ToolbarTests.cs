using HackNyang.SCC.Core;

namespace HackNyang.SCC.Tests;

public class ToolbarTests
{
    [Fact]
    public void Custom_rows_and_hidden_tools_survive_restart_and_reset_is_local()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);
        var settings = store.Load();
        settings.Hotkeys.Annotation["pen"] = "Ctrl+Alt+P";
        settings.Toolbar.Layout = "vertical";
        settings.Toolbar.Items = [new("arrow"), new("pen", true, true), new("text")];
        Assert.True(store.Save());
        var loaded = new SettingsStore(dir.Path).Load();
        var rows = ToolbarLayout.VisibleRows(loaded.Toolbar.Items);
        Assert.Equal("arrow", Assert.Single(rows[0]));
        Assert.Equal("text", rows[1][0]);
        Assert.DoesNotContain("pen", rows.SelectMany(r => r));
        Assert.Equal("vertical", loaded.Toolbar.Layout);
        loaded.Toolbar.Items = ToolbarLayout.Defaults();
        Assert.Equal(5, ToolbarLayout.VisibleRows(loaded.Toolbar.Items).Count);
        Assert.Equal("Ctrl+Alt+P", loaded.Hotkeys.Annotation["pen"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("[]")]
    [InlineData("[null,{},42,{\"id\":\"bad\"},{\"id\":\"pen\"},{\"id\":\"pen\"}]")]
    [InlineData("[{\"id\":\"pen\",\"hidden\":true}]")]
    public void Invalid_items_do_not_reset_unrelated_preferences(string items)
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Path);
        File.WriteAllText(store.FilePath, "{\"toolbar\":{\"pinned\":true,\"items\":" + items + "},\"pen\":{\"widthDip\":7}}");
        var settings = store.Load();
        Assert.True(settings.Toolbar.Pinned);
        Assert.Equal(7, settings.Pen.WidthDip);
        var tools = settings.Toolbar.Items;
        Assert.Equal(ToolbarLayout.Defaults().Count, tools.Select(x => x.Id).Distinct().Count());
        Assert.All(tools, x => Assert.NotEmpty(x.Label));
        Assert.NotEmpty(ToolbarLayout.VisibleRows(tools));
    }
}
