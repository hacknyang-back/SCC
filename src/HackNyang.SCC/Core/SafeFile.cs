using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Text;
using Microsoft.Win32.SafeHandles;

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
        var options = (attributes & FileAttributes.Encrypted) != 0 ? FileOptions.Encrypted : FileOptions.None;
        bool created = false;
        try
        {
            using (var fs = acl == null
                ? new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                : new FileInfo(tmp).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadPermissions,
                    FileShare.None, 4096, options, acl))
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
            if (acl.AreAccessRulesProtected)
            {
                // 새 파일을 만들 때 Windows가 생략한 자동 상속 처리 상태도 원래대로 반영한다.
                acl.SetAccessRuleProtection(true, true);
                new FileInfo(tmp).SetAccessControl(acl);
            }
            // ReplaceFile은 강제 종료 시 기존 이름이 사라진 채 끝날 수 있다. 두 경로 모두 이름을 한 번만 바꾼다.
            const int sharingViolation = unchecked((int)0x80070020);
            try { File.Move(tmp, path, true); }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException { HResult: sharingViolation })
            {
                ReplaceWhileReading(tmp, path);
            }
        }
        catch
        {
            // 기존 파일까지 사라졌다면 다 쓴 임시 파일이 유일한 사본일 수 있다.
            try { if (created && (acl == null || File.Exists(path))) File.Delete(tmp); } catch { }
            throw;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, byte[] info, uint size);

    private static void ReplaceWhileReading(string tmp, string path)
    {
        // 삭제 공유를 허용한 동기화 프로그램의 열린 핸들은 계속 이전 파일을 가리켜야 한다.
        // 공유를 거절한 파일까지 교체하지 않도록 대상의 DELETE 접근을 먼저 확인하고 유지한다.
        using var old = new FileInfo(path).Create(FileMode.Open, FileSystemRights.Read | FileSystemRights.Delete,
            FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None, null);
        using var ready = new FileInfo(tmp).Create(FileMode.Open, FileSystemRights.Write | FileSystemRights.Delete,
            FileShare.None, 4096, FileOptions.None, null);
        const int fileRenameInfoEx = 22, replaceIfExists = 1, posixSemantics = 2;
        // FILE_RENAME_INFO의 Flags, 정렬된 빈 RootDirectory 핸들, 이름 바이트 수와 UTF-16 이름.
        int lengthOffset = 2 * IntPtr.Size;
        var name = Path.GetFullPath(path);
        var info = new byte[lengthOffset + sizeof(int) + Encoding.Unicode.GetByteCount(name)];
        BitConverter.TryWriteBytes(info, replaceIfExists | posixSemantics);
        int bytes = Encoding.Unicode.GetBytes(name, info.AsSpan(lengthOffset + sizeof(int)));
        BitConverter.TryWriteBytes(info.AsSpan(lengthOffset), bytes);
        if (!SetFileInformationByHandle(ready.SafeFileHandle, fileRenameInfoEx, info, (uint)info.Length))
            throw new IOException("파일 이름을 바꾸지 못했습니다.", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
    }

    public static void WriteText(string path, string content) => Write(path, s => s.Write(new UTF8Encoding(false).GetBytes(content)));
}
