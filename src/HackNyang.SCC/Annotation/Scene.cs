using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;

namespace HackNyang.SCC.Annotation;

/// <summary>실행 취소 단위가 되는 장면의 편집 상태.</summary>
public sealed class SceneState
{
    public List<Annot> Objects { get; set; } = new();
    public RectD? Crop { get; set; }
    /// <summary>번호 초기화 시 시작 번호.</summary>
    public int NumberStart { get; set; } = 1;
    /// <summary>이 Id 이하의 번호는 초기화 이전 묶음 — 다음 번호 계산에서 제외.</summary>
    public int NumberAfterId { get; set; }

    public SceneState Clone() => new()
    {
        Objects = Objects.Select(o => o.Clone()).ToList(),
        Crop = Crop,
        NumberStart = NumberStart,
        NumberAfterId = NumberAfterId,
    };

    /// <summary>다음 자동 번호. 마지막 번호를 실행 취소하면 자연스럽게 그 번호부터 다시 이어진다.</summary>
    public int NextNumber()
    {
        var last = Objects.OfType<NumberAnnot>().Where(n => n.Id > NumberAfterId).OrderByDescending(n => n.Id).FirstOrDefault();
        return last == null ? NumberStart : last.Value + 1;
    }
}

/// <summary>스냅샷 방식 실행 취소. 상한을 두어 메모리를 제한한다.</summary>
public sealed class UndoHistory
{
    private readonly LinkedList<SceneState> _undo = new();
    private readonly Stack<SceneState> _redo = new();
    public int Limit { get; set; } = 200;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>변경 직전 상태를 기록한다.</summary>
    public void Record(SceneState before)
    {
        _undo.AddLast(before.Clone());
        while (_undo.Count > Limit) _undo.RemoveFirst();
        _redo.Clear();
    }

    public SceneState? Undo(SceneState current)
    {
        if (_undo.Count == 0) return null;
        var prev = _undo.Last!.Value;
        _undo.RemoveLast();
        _redo.Push(current.Clone());
        return prev;
    }

    public SceneState? Redo(SceneState current)
    {
        if (_redo.Count == 0) return null;
        _undo.AddLast(current.Clone());
        return _redo.Pop();
    }

    public void Clear() { _undo.Clear(); _redo.Clear(); }
}

/// <summary>캡처 한 장과 그 위의 판서. 원본 픽셀은 바뀌지 않는다.</summary>
public sealed class Scene
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>원본 픽셀 보관소. 같은 화면을 찍은 장면끼리 공유할 수 있다.</summary>
    public SceneImage Pixels { get; init; } = null!;
    /// <summary>원본 비트맵. 내려놓은 장면이면 이때 되살린다.</summary>
    public BitmapSource Image { get => Pixels.Get(); init => Pixels = new SceneImage(value); }
    public ulong ImageHash { get; init; }
    public DateTime CapturedAt { get; init; } = DateTime.Now;
    public string Source { get; init; } = "monitor";
    public Int32Rect ScreenRect { get; init; }

    public SceneState State { get; set; } = new();
    public UndoHistory History { get; } = new();
    private int _nextId = 1;

    /// <summary>사용자가 직접 보관을 선택했다.</summary>
    public bool Kept { get; set; }
    /// <summary>판서가 한 번이라도 생겼다(Recall 보관 대상).</summary>
    public bool EverAnnotated { get; set; }
    public bool LooksBlack { get; init; }

    // 강의 세션 메타데이터(사용자가 직접 입력한 텍스트만).
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Command { get; set; } = "";
    public string Notes { get; set; } = "";
    public bool Excluded { get; set; }
    public int Order { get; set; }
    /// <summary>세션 프로젝트에 기록된 폴더(없으면 null).</summary>
    public string? ProjectFolder { get; set; }
    private bool _dirty;
    /// <summary>저장할 변경이 있다.</summary>
    public bool Dirty { get => _dirty; set { _dirty = value; if (value) { Revision++; DrawingRevision++; } } }
    /// <summary>바뀔 때마다 커진다. 같은 내용을 다시 그리거나 저장하지 않는 데 쓴다.</summary>
    public int Revision { get; private set; }
    internal int DrawingRevision { get; private set; }
    internal void MetadataChanged() { _dirty = true; Revision++; }
    /// <summary>자동 저장한 파일(다시 떠날 때 같은 파일을 갱신한다).</summary>
    public string? AutoSavedPath { get; set; }
    public int AutoSavedRevision { get; set; } = -1;

    public int PixelWidth => Pixels.Width;
    public int PixelHeight => Pixels.Height;
    public long EstimatedBytes => Pixels.Bytes;
    public bool HasAnnotations => State.Objects.Count > 0 || State.Crop != null;

    public int NewId()
    {
        if (State.Objects.Count > 0) _nextId = Math.Max(_nextId, State.Objects.Max(o => o.Id) + 1);
        _nextId = Math.Max(_nextId, State.NumberAfterId + 1);
        return _nextId++;
    }

    /// <summary>변경을 실행 취소 기록과 함께 적용한다.</summary>
    public void Apply(Action<SceneState> change)
    {
        History.Record(State);
        change(State);
        EverAnnotated |= HasAnnotations;
        Dirty = true;
    }

    public bool Undo()
    {
        var s = History.Undo(State);
        if (s == null) return false;
        State = s; Dirty = true;
        return true;
    }

    public bool Redo()
    {
        var s = History.Redo(State);
        if (s == null) return false;
        State = s; Dirty = true;
        EverAnnotated |= HasAnnotations;
        return true;
    }

    // 정지 판서의 일반 지우기·실행 취소는 현재 확정한 보호 범위를 넘지 않는다.
    internal void ClearInk(int start)
    {
        Apply(s => { s.Objects.RemoveAll(o => !o.IsMask); s.NumberStart = start; s.NumberAfterId = 0; });
    }

    internal bool StepInk(bool redo)
    {
        var before = State;
        if (!(redo ? Redo() : Undo())) return false;
        State.Objects.RemoveAll(o => o.IsMask);
        State.Objects.AddRange(before.Objects.Where(o => o.IsMask));
        State.Crop = before.Crop;
        return true;
    }

    internal SceneState DisplayState(bool hideInk) => hideInk
        ? new SceneState { Objects = State.Objects.Where(o => o.IsMask).ToList(), Crop = State.Crop }
        : State;

    internal bool Protected => HasMasks || State.Crop != null;
    public bool HasMasks => State.Objects.Any(o => o.IsMask);

    public static ulong HashPixels(BitmapSource bmp)
    {
        // FNV-1a 64 on a sparse sample + size: 중복 캡처 비트맵 공유용(빠른 근사, 충돌 시 전체 비교).
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        var row = new byte[stride];
        ulong hash = 1469598103934665603UL;
        void Mix(ulong v) { hash ^= v; hash *= 1099511628211UL; }
        Mix((ulong)w); Mix((ulong)h);
        int step = Math.Max(1, h / 64);
        for (int y = 0; y < h; y += step)
        {
            bmp.CopyPixels(new Int32Rect(0, y, w, 1), row, stride, 0);
            for (int i = 0; i < row.Length; i += 16) Mix(BitConverter.ToUInt32(row, i) | 0xFF000000u);
        }
        return hash;
    }

    public static bool SamePixels(BitmapSource a, BitmapSource b)
    {
        if (a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight) return false;
        int stride = a.PixelWidth * 4;
        var ra = new byte[stride]; var rb = new byte[stride];
        for (int y = 0; y < a.PixelHeight; y++)
        {
            a.CopyPixels(new Int32Rect(0, y, a.PixelWidth, 1), ra, stride, 0);
            b.CopyPixels(new Int32Rect(0, y, b.PixelWidth, 1), rb, stride, 0);
            if (ra.AsSpan().SequenceEqual(rb)) continue;
            if (a.Format != System.Windows.Media.PixelFormats.Bgr32 && b.Format != System.Windows.Media.PixelFormats.Bgr32) return false;
            for (int i = 0; i < stride; i += 4)
                if (((BitConverter.ToUInt32(ra, i) ^ BitConverter.ToUInt32(rb, i)) & 0xFFFFFF) != 0) return false;
        }
        return true;
    }
}
