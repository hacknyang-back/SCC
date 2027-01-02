using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Annotation;
using HackNyang.SCC.Core;
using HackNyang.SCC.Session;

namespace HackNyang.SCC.Tests;

public class ReleaseGuardTests
{
    [Fact]
    public void Overwrite_keeps_hidden_attribute()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "private.json");
        File.WriteAllText(path, "old");
        File.SetAttributes(path, FileAttributes.Hidden);
        SafeFile.WriteText(path, "new");
        Assert.Equal("new", File.ReadAllText(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void Private_file_stays_private_during_and_after_overwrite()
    {
        using var dir = new TempDir();
        var file = new FileInfo(Path.Combine(dir.Path, "private.json"));
        File.WriteAllText(file.FullName, "old");
        using var identity = WindowsIdentity.GetCurrent();
        var acl = new FileSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        file.SetAccessControl(acl);
        const AccessControlSections access = AccessControlSections.Access;
        void CheckPrivate(FileSecurity actual)
        {
            Assert.True(actual.AreAccessRulesProtected);
            var rule = Assert.Single(actual.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>());
            Assert.Equal(identity.User, rule.IdentityReference);
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
        }
        var original = file.GetAccessControl(access);
        CheckPrivate(original);
        SafeFile.Write(file.FullName, stream =>
        {
            CheckPrivate(((FileStream)stream).GetAccessControl());
            stream.WriteByte(42);
        });
        var saved = file.GetAccessControl(access);
        CheckPrivate(saved);
        Assert.Equal(original.GetSecurityDescriptorSddlForm(access), saved.GetSecurityDescriptorSddlForm(access));
        Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(file.FullName));
    }

    [Fact]
    public void Shared_readers_keep_the_old_bytes_and_new_opens_see_the_full_save()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "한글 장면.json");
        SafeFile.WriteText(path, "장면 0");
        File.SetAttributes(path, FileAttributes.Hidden);
        for (int i = 1; i <= 30; i++)
        {
            using var reader = new StreamReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete));
            SafeFile.WriteText(path, $"장면 {i}");
            Assert.Equal($"장면 {i - 1}", reader.ReadToEnd());
            Assert.Equal($"장면 {i}", File.ReadAllText(path));
            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
        }
        Assert.Single(Directory.EnumerateFiles(dir.Path));
    }

    [Fact]
    public void Read_only_target_is_never_replaced()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "locked.json");
        SafeFile.WriteText(path, "old");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.ThrowsAny<Exception>(() => SafeFile.WriteText(path, "new"));
            Assert.Equal("old", File.ReadAllText(path));
            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
            Assert.Single(Directory.EnumerateFiles(dir.Path));
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    [Fact]
    public void Failed_first_write_removes_incomplete_data()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "first.png");
        Assert.Throws<IOException>(() => SafeFile.Write(path, stream =>
        {
            stream.WriteByte(42);
            throw new IOException("interrupted");
        }));
        Assert.Empty(Directory.EnumerateFiles(dir.Path));
    }

    [Fact]
    public void New_save_never_overwrites_a_concurrent_creation()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "new.png");
        Assert.ThrowsAny<IOException>(() => SafeFile.Write(path, stream =>
        {
            File.WriteAllText(path, "other");
            stream.WriteByte(42);
        }));
        Assert.Equal("other", File.ReadAllText(path));
        Assert.Single(Directory.EnumerateFiles(dir.Path));
    }

    [Fact]
    public void Export_cancellation_spares_a_concurrently_created_folder() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Path, "student");
        var note = Path.Combine(target, "README.md");
        Assert.ThrowsAny<OperationCanceledException>(() => Exporter.ExportStudent("A",
            [ProtectionTests.Private(Colors.Magenta)], target, true, true, (_, _) =>
            {
                Directory.CreateDirectory(target);
                File.WriteAllText(note, "other");
                throw new OperationCanceledException();
            }));
        Assert.Equal("other", File.ReadAllText(note));
        Assert.Single(Directory.EnumerateFileSystemEntries(dir.Path));
        Assert.Single(Directory.EnumerateFileSystemEntries(target));
    });

    [Fact]
    public void Enlarging_to_130_percent_never_interpolates_secret_pixels() => Sta.Run(() =>
    {
        static BitmapSource View(Color secret)
        {
            var scene = ProtectionTests.Private(secret);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(1.3, 1.3));
                Renderer.RenderScene(dc, scene.Image, scene.State);
            }
            var bitmap = new RenderTargetBitmap(156, 104, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return bitmap;
        }
        var a = View(Colors.Magenta);
        Assert.True(Scene.SamePixels(a, View(Colors.Lime)));
        Assert.Equal(Colors.Bisque, Img.At(a, 15, 15));
        Assert.Equal(Color.FromRgb(18, 18, 18), Img.At(a, 50, 35));
    });
}
