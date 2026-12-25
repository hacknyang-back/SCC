using System.Reflection;
using System.Runtime.InteropServices;
using HackNyang.SCC.Core;

namespace HackNyang.SCC.Tests;

/// <summary>남에게 받은 설정 파일이 화면을 다른 곳에 저장하게 만들지 못하는지 본다.</summary>
public class ImportedSettingsTests
{
    private static AppSettings Import(string json)
    {
        using var d = new TempDir();
        var path = Path.Combine(d.Path, "in.json");
        File.WriteAllText(path, json);
        return SettingsStore.ReadForImport(path);
    }

    private const string Risky = """
        { "schemaVersion": 1, "pen": { "widthDip": 7 },
          "general": { "launchAtLogin": true },
          "save": { "autoSave": true, "folder": "\\\\server.example\\share" },
          "session": { "startOnLaunch": true, "projectsFolder": "D:\\other" } }
        """;

    [Fact]
    public void Import_lists_every_change_to_where_and_when_screens_are_saved()
    {
        var lines = ImportReview.Changes(new AppSettings(), Import(Risky));
        Assert.Equal(5, lines.Count);
        Assert.Contains(lines, l => l.Contains(@"\\server.example\share"));
        Assert.Contains(lines, l => l.Contains(@"D:\other"));
    }

    [Fact]
    public void Keeping_this_pc_values_still_imports_the_rest()
    {
        var mine = new AppSettings();
        mine.Save.Folder = @"C:\mine";
        var merged = ImportReview.KeepLocal(mine, Import(Risky));
        Assert.Equal(7, merged.Pen.WidthDip);
        Assert.Equal(@"C:\mine", merged.Save.Folder);
        Assert.Null(merged.Session.ProjectsFolder);
        Assert.False(merged.Save.AutoSave);
        Assert.False(merged.Session.StartOnLaunch);
        Assert.False(merged.General.LaunchAtLogin);
        Assert.Empty(ImportReview.Changes(mine, merged));
    }

    [Fact]
    public void Import_that_only_changes_tools_asks_nothing() =>
        Assert.Empty(ImportReview.Changes(new AppSettings(), Import("""{ "schemaVersion": 1, "pen": { "widthDip": 7 } }""")));

    [Fact]
    public void A_folder_name_cannot_add_lines_or_hide_text_in_the_question()
    {
        var next = new AppSettings();
        next.Save.Folder = "D:\\a\n\n\u202Egnp" + new string('x', 5000);
        var line = Assert.Single(ImportReview.Changes(new AppSettings(), next));
        Assert.DoesNotContain(line, c => char.IsControl(c) || c == '\u202E');
        Assert.True(line.Length < 300);
    }

    [Fact]
    public void Turning_automatic_saving_off_asks_nothing()
    {
        var mine = new AppSettings();
        mine.Save.AutoSave = mine.Session.StartOnLaunch = mine.General.LaunchAtLogin = true;
        Assert.Empty(ImportReview.Changes(mine, new AppSettings()));
    }
}

/// <summary>EXE 가 있는 폴더(예: 다운로드 폴더)에 놓인 파일을 Windows 의 것으로 잘못 부르지 않는지 본다.</summary>
public class SystemFilesTests
{
    [Fact]
    public void Explorer_is_started_by_its_full_path()
    {
        Assert.True(Path.IsPathFullyQualified(SystemFiles.Explorer));
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.Windows), Path.GetDirectoryName(SystemFiles.Explorer), ignoreCase: true);
        Assert.True(File.Exists(SystemFiles.Explorer));
    }

    [Fact]
    public void Own_native_calls_look_only_in_system32() =>
        Assert.Equal(DllImportSearchPath.System32, typeof(AppInfo).Assembly.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths);
}
