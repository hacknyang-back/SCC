using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HackNyang.SCC.Core;

/// <summary>
/// 가져온 설정이 "화면을 어디에, 언제 저장하는가"를 바꾸는지 살핀다. 도구 모양이나 색과 달리 이 값들은
/// 남에게 받은 파일이면 강의 화면을 모르는 폴더나 네트워크 공유에 쌓을 수 있으므로 그대로 받지 않고 먼저 보여 준다.
/// </summary>
public static class ImportReview
{
    /// <summary>바뀌는 것을 사람이 읽을 문장으로. 비어 있으면 묻지 않고 가져와도 된다.</summary>
    public static List<string> Changes(AppSettings mine, AppSettings next)
    {
        var lines = new List<string>();
        void Folder(string name, string? from, string? to, string standard)
        {
            string old = Or(from, standard), now = Or(to, standard);
            if (!string.Equals(old, now, StringComparison.OrdinalIgnoreCase)) lines.Add($"{name}: {OneLine(RealPath(now))}");
        }
        void Switch(string text, bool from, bool to) { if (to != from) lines.Add($"{text}: {(to ? "켬" : "끔")}"); }
        Folder("이미지 저장 폴더", mine.Save.Folder, next.Save.Folder, AppInfo.DefaultPicturesFolder);
        Folder("강의 프로젝트 폴더", mine.Session.ProjectsFolder, next.Session.ProjectsFolder, AppInfo.DefaultProjectsFolder);
        Switch("판서가 생기면 세션 장면으로 기록", mine.Session.RecordOnFirstStroke, next.Session.RecordOnFirstStroke);
        Switch("판서 화면을 닫을 때 자동으로 저장", mine.Save.AutoSave, next.Save.AutoSave);
        Switch("SCC를 켜면 바로 강의 세션 기록", mine.Session.StartOnLaunch, next.Session.StartOnLaunch);
        Switch("Windows에 로그인하면 SCC 자동 시작", mine.General.LaunchAtLogin, next.General.LaunchAtLogin);
        return lines;
    }

    /// <summary>위 항목만 이 PC의 값으로 두고 나머지는 가져온 값을 쓴다.</summary>
    public static AppSettings KeepLocal(AppSettings mine, AppSettings next)
    {
        next = SettingsStore.Clone(next);
        next.Save.Folder = mine.Save.Folder;
        next.Session.ProjectsFolder = mine.Session.ProjectsFolder;
        next.Session.RecordOnFirstStroke = mine.Session.RecordOnFirstStroke;
        next.Save.AutoSave = mine.Save.AutoSave;
        next.Session.StartOnLaunch = mine.Session.StartOnLaunch;
        next.General.LaunchAtLogin = mine.General.LaunchAtLogin;
        return next;
    }

    /// <summary>"..\" 가 섞인 경로는 실제로 가리키는 곳을 보여 준다.</summary>
    private static string RealPath(string path)
    {
        try { return Path.GetFullPath(path); } catch (Exception) { return path; }
    }

    /// <summary>보이지 않지만 글자로 분류되는 채움 문자.</summary>
    private const string Fillers = "\u115F\u1160\u2800\u3164\uFFA0";

    /// <summary>폴더 이름에 줄 바꿈이나 글자 방향을 바꾸는 문자를 넣어 물음의 내용을 속이지 못하게 한다. 길면 앞과 끝을 함께 보여 준다.</summary>
    private static string OneLine(string text)
    {
        var shown = string.Concat(text.Select(c => char.IsControl(c) || Fillers.Contains(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? '?' : c));
        return shown.Length > 160 ? shown[..90] + " … " + shown[^60..] : shown;
    }

    private static string Or(string? value, string standard) => string.IsNullOrWhiteSpace(value) ? standard : value.Trim();
}
