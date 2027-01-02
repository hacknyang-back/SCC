using System;
using System.IO;
using System.Security.AccessControl;
using System.Text;

namespace HackNyang.SCC.Core;

/// <summary>
/// 파일을 통째로 바꿔 쓴다. 새 내용을 옆에 다 쓰고 디스크에 내려간 것을 확인한 다음 이름을 한 번에 바꾼다.
/// 저장 도중에 꺼지거나 실패해도 앞서 저장한 파일이 그대로 남고, 실패는 예외로 알린다.
/// </summary>
internal static class SafeFile
{
    public static void Write(string path, Action<Stream> write)
    {
        var tmp = Path.Combine(Path.GetDirectoryName(path) ?? "", ".scc-" + Guid.NewGuid().ToString("N") + ".tmp");
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { attributes = 0; }

        // 기존 파일의 권한을 확인하지 못하면 더 넓은 폴더 기본 권한으로 내용을 쓰지 않는다.
        var acl = attributes == 0 ? null : new FileInfo(path).GetAccessControl(AccessControlSections.Access);
        bool created = false;
        try
        {
            using (var fs = acl == null
                ? new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                : new FileInfo(tmp).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadPermissions,
                    FileShare.None, 4096, FileOptions.None, acl))
            {
                created = true;
                write(fs);
                fs.Flush(true);
            }
            if (acl == null)
            {
                File.Move(tmp, path); // 저장 중 같은 이름이 생겼다면 덮어쓰지 않는다
                return;
            }
            var flags = attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.NotContentIndexed);
            if (flags != 0) File.SetAttributes(tmp, flags | FileAttributes.Archive);
            File.Replace(tmp, path, null, ignoreMetadataErrors: false);
        }
        catch
        {
            // 기존 파일까지 사라졌다면 다 쓴 임시 파일이 유일한 사본일 수 있다.
            try { if (created && (acl == null || File.Exists(path))) File.Delete(tmp); } catch { }
            throw;
        }
    }

    public static void WriteText(string path, string content) => Write(path, s => s.Write(new UTF8Encoding(false).GetBytes(content)));
}
