using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Session;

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

    /// <summary>자동 저장이 말없이 꺼지면 강의를 잃을 수 있다.</summary>
    [Fact]
    public void Turning_automatic_saving_off_is_shown_too()
    {
        var mine = new AppSettings();
        mine.Save.AutoSave = mine.Session.StartOnLaunch = mine.General.LaunchAtLogin = true;
        Assert.Equal(3, ImportReview.Changes(mine, new AppSettings()).Count);
        Assert.True(ImportReview.KeepLocal(mine, new AppSettings()).Save.AutoSave);
    }

    /// <summary>파일에 없는 값은 기본값(켬)이 되므로, 펜만 담긴 파일도 꺼 둔 장면 기록을 다시 켤 수 있다.</summary>
    [Fact]
    public void Scene_recording_that_was_turned_off_does_not_come_back_unasked()
    {
        var mine = new AppSettings();
        mine.Session.RecordOnFirstStroke = false;
        var next = Import("""{ "schemaVersion": 1, "pen": { "widthDip": 7 } }""");
        Assert.Single(ImportReview.Changes(mine, next));
        Assert.False(ImportReview.KeepLocal(mine, next).Session.RecordOnFirstStroke);
    }

    [Fact]
    public void A_long_folder_shows_where_it_really_ends()
    {
        var next = new AppSettings();
        next.Save.Folder = @"C:\Users\me\Pictures\" + new string('a', 300) + @"\..\..\..\Public\" + "\u3164x";
        var line = Assert.Single(ImportReview.Changes(new AppSettings(), next));
        Assert.Contains(@"C:\Users\Public", line);
        Assert.DoesNotContain('\u3164', line);

        next.Save.Folder = @"C:\" + new string('a', 300) + @"\end";
        Assert.EndsWith(@"\end", Assert.Single(ImportReview.Changes(new AppSettings(), next)));
    }

    /// <summary>파일 이름 규칙은 가져올 때 묻지 않으므로, 어떤 규칙이 와도 저장은 되어야 한다.</summary>
    [Theory]
    [InlineData("{seq:D999999}")]
    [InlineData("{seq:n999999}")]
    [InlineData("{seq:D99}{seq:D99}{seq:D99}")]
    [InlineData("{date:F}{date:F}{date:F}{date:F}{date:F}{date:F}{date:F}{date:F}{date:F}{date:F}{date:F}{date:F}")]
    [InlineData("LONG")]
    public void A_file_name_rule_from_a_file_cannot_make_saving_fail(string pattern)
    {
        using var d = new TempDir();
        if (pattern == "LONG") pattern = new string('a', 400);
        var save = Import("{ \"schemaVersion\": 1, \"save\": { \"pattern\": \"" + pattern + "\" } }").Save;
        Assert.InRange(FileNaming.Expand(save.Pattern, DateTime.Now, 1).Length, 1, 200);
        var path = FileNaming.NextPath(d.Path, save.Pattern, ".png", DateTime.Now);
        SceneSerializer.SavePng(Img.Solid(4, 4, Colors.White), path);
        Assert.True(File.Exists(path));
    }

    [Theory]
    [InlineData("{seq:0000}", "0007")]
    [InlineData("{seq:D4}", "0007")]
    [InlineData("{seq}", "007")]
    public void Ordinary_number_rules_stay_as_they_were(string pattern, string expected) =>
        Assert.Equal(expected, FileNaming.Expand(pattern, DateTime.Now, 7));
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

    /// <summary>.NET 을 올렸을 때 CoreLib 이 새 DLL 을 쓰기 시작하면 여기서 드러난다.</summary>
    [Fact]
    public void Every_windows_dll_that_corelib_uses_is_loaded_from_system32_first()
    {
        using var pe = new PEReader(File.OpenRead(typeof(object).Assembly.Location));
        var md = pe.GetMetadataReader();
        var used = md.MethodDefinitions.Select(h => md.GetMethodDefinition(h).GetImport()).Where(i => !i.Module.IsNil)
            .Select(i => md.GetString(md.GetModuleReference(i.Module).Name)).Distinct()
            .Except(new[] { "QCall", "hostpolicy", "System.Globalization.Native" }); // .NET 안에 들어 있어 파일로 찾지 않는다

        var first = typeof(SystemFiles.CoreLibraries).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.Value).OfType<string>();

        Assert.Empty(used.Except(first)); // 대소문자까지 같아야 한다
    }

    [Fact]
    public void Loading_the_windows_dlls_first_does_nothing_else() => SystemFiles.CoreLibraries.LoadFromSystem32();
}

/// <summary>남에게 받았거나 일부가 망가진 강의 프로젝트.</summary>
public class ReceivedProjectTests
{
    private static string SceneFile(LectureSession s) => Path.Combine(s.Scenes[0].ProjectFolder!, "scene.json");

    private static LectureSession Project(string root)
    {
        var s = LectureSession.Create(root);
        var scene = new Scene { Image = Img.Solid(60, 40, Colors.White), Title = "t" };
        scene.Apply(st =>
        {
            st.Objects.Add(new StrokeAnnot { Points = { new Pt(1, 1), new Pt(9, 9) }, Color = "#FF0000", Width = 3 });
            st.Objects.Add(new TextAnnot { Text = "abc", FontSize = 26, Color = "#FF0000" });
            st.Objects.Add(new NumberAnnot { Diameter = 36, Color = "#FF0000" });
        });
        s.Track(scene);
        return s;
    }

    [Theory]
    [InlineData("\"text\": \"abc\"", "\"text\": null")]
    [InlineData("\"fontSize\": 26", "\"fontSize\": -1")]
    [InlineData("\"fontSize\": 26", "\"fontSize\": 1e308")]
    [InlineData("\"points\": [", "\"points\": null, \"x\": [")]
    [InlineData("\"diameter\": 36", "\"diameter\": 0")]
    [InlineData("\"diameter\": 36", "\"diameter\": -1e308")]
    [InlineData("\"diameter\": 36", "\"diameter\": 1e30")]
    public void One_broken_annotation_does_not_stop_the_whole_export(string from, string to) => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = Project(d.Path);
        var json = File.ReadAllText(SceneFile(s));
        Assert.Contains(from, json);
        File.WriteAllText(SceneFile(s), json.Replace(from, to));
        var scenes = LectureSession.Open(s.Folder).Scenes.Select(Exporter.Snapshot).ToList();
        Assert.Equal(1, Exporter.ExportStudent("n", scenes, Path.Combine(d.Path, "out"), true, true).Scenes);
    });

    [Fact]
    public void Scene_id_from_a_file_cannot_name_another_folder() => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = Project(d.Path);
        File.WriteAllText(SceneFile(s), File.ReadAllText(SceneFile(s)).Replace(s.Scenes[0].Id, @"x\\..\\..\\..\\..\\outside"));
        var received = LectureSession.Open(s.Folder).Scenes.Single();
        var mine = LectureSession.Create(d.Path, "mine");
        mine.Add(received);
        Assert.Equal(Path.Combine(mine.Folder, "scenes"), Path.GetDirectoryName(Path.GetFullPath(received.ProjectFolder!)));
    });

    /// <summary>내보내는 동안에는 앱을 끌 수 없다. 글 하나 때문에 내보내기가 끝나지 않으면 작업 관리자로 꺼야 한다.</summary>
    [Theory]
    [InlineData("x", '`', "a")]
    [InlineData("", '`', "a")]
    [InlineData("", '~', "a\n")]
    public async Task Text_with_long_rows_of_code_marks_is_still_exported_quickly(string before, char mark, string after)
    {
        var text = before + new string(mark, 20_000) + string.Concat(Enumerable.Repeat(after, 20_000));
        var work = Task.Run(() => Exporter.BuildMarkdown("n", new List<Exporter.StudentScene> { new() { Title = "t", Description = text, Final = "a.png" } }));
        Assert.True(await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(5))) == work, "5초 안에 끝나지 않음");
    }

    private static void SaveAs(BitmapEncoder encoder, BitmapSource image, string path)
    {
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    /// <summary>SCC 는 원본을 PNG 로만 쓴다. 다른 형식을 받아 주면 PC 에 깔린 온갖 그림 해독기까지 남의 파일을 읽게 된다.</summary>
    [Theory]
    [InlineData(typeof(BmpBitmapEncoder))]
    [InlineData(typeof(TiffBitmapEncoder))]
    [InlineData(typeof(WmpBitmapEncoder))]
    [InlineData(typeof(PngBitmapEncoder), 1)]
    public void Only_png_is_read_as_the_original_picture(Type encoder, int opened = 0) => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = Project(d.Path);
        SaveAs((BitmapEncoder)Activator.CreateInstance(encoder)!, Img.Solid(60, 40, Colors.White), Path.Combine(s.Scenes[0].ProjectFolder!, "original.png"));
        Assert.Equal(opened, LectureSession.Open(s.Folder).Scenes.Count);
    });

    /// <summary>몇 KB 짜리 PNG 도 풀면 몇 GB 가 될 수 있다. 8K 모니터 네 대를 한 번에 찍은 크기까지만 연다.</summary>
    [Theory]
    [InlineData(15360, 8640, 1)]
    [InlineData(16000, 16000, 0)]
    public void A_small_file_cannot_unpack_into_a_huge_picture(int w, int h, int opened) => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = Project(d.Path);
        int stride = (w + 7) / 8;
        SaveAs(new PngBitmapEncoder(), BitmapSource.Create(w, h, 96, 96, PixelFormats.BlackWhite, null, new byte[stride * h], stride), Path.Combine(s.Scenes[0].ProjectFolder!, "original.png"));
        Assert.Equal(opened, LectureSession.Open(s.Folder).Scenes.Count);
    });

    /// <summary>가로 10픽셀짜리 긴 그림을 목록 크기로 늘리면 픽셀이 수백 배가 된다.</summary>
    [Fact]
    public void Previews_never_make_a_picture_bigger() => Sta.Run(() =>
    {
        var s = new Scene { Image = Img.Solid(10, 5000, Colors.White) };
        foreach (var made in new[] { UI.SessionWindow.MakeThumbnail(s, 200), Overlay.FreezeWindow.Thumb(s, 168, 110) })
            Assert.InRange(made.PixelWidth * made.PixelHeight, 1, 10 * 5000);
    });

    [Theory]
    [InlineData("..")]
    [InlineData(".. ")]
    [InlineData(@"..\\..")]
    [InlineData("a/../..")]
    [InlineData("OWN", 1)]
    public void Scene_list_cannot_point_outside_the_scenes_folder(string name, int opened = 0) => Sta.Run(() =>
    {
        using var d = new TempDir();
        var s = Project(d.Path);
        foreach (var place in new[] { s.Folder, d.Path }) SceneSerializer.SaveToFolder(new Scene { Image = Img.Solid(4, 4, Colors.White), Title = "밖" }, place);
        if (name == "OWN") name = Path.GetFileName(s.Scenes[0].ProjectFolder!);
        File.WriteAllText(Path.Combine(s.Folder, "project.json"), "{ \"scenes\": [\"" + name + "\"] }");
        Assert.Equal(opened, LectureSession.Open(s.Folder).Scenes.Count);
    });
}
