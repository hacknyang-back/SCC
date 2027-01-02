using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Imaging;
using HackNyang.SCC.Capture;

namespace HackNyang.SCC.Annotation;

/// <summary>
/// 메모리 임시 기록(Recall). 첫 판서가 생긴 장면과 사용자가 보관한 장면만 담는다.
/// 보고 있지 않은 장면은 무손실로 압축해 둔다. 장수 상한과 메모리 상한을 함께 적용하고 오래된 장면부터 정리한다. 디스크에 쓰지 않는다.
/// </summary>
public sealed class RecallStore
{
    private readonly List<Scene> _scenes = new();
    public int MaxScenes { get; set; } = 12;
    public long CacheBytes { get; set; } = 128L * 1024 * 1024;
    public bool Enabled { get; set; } = true;

    public IReadOnlyList<Scene> Scenes => _scenes;
    public event Action? Changed;
    internal Scene? Baseline { get; set; }
    internal long KeptBytes => _scenes.Where(s => s.Kept).Select(s => s.Pixels).Distinct().Sum(p => p.Bytes);

    /// <summary>
    /// 같은 픽셀의 기존 비트맵이 있으면 공유해 메모리를 줄인다. 앞 장면이 이미 압축되어 있으면 여기서 풀어 견주지 않는다.
    /// 화면이 멈추기를 기다리는 순간이기 때문이다. 이때는 나중에 압축한 결과끼리 견주어 한 벌로 합친다.
    /// </summary>
    public Scene CreateScene(CaptureResult cap)
    {
        var hash = Scene.HashPixels(cap.Image);
        var alike = _scenes.Where(s => s.ImageHash == hash && s.PixelWidth == cap.Image.PixelWidth && s.PixelHeight == cap.Image.PixelHeight).ToList();
        var twin = alike.FirstOrDefault(s => !s.Pixels.IsSettled && SameScreen(s, cap));
        return new Scene
        {
            Pixels = twin?.Pixels ?? new SceneImage(cap.Image, alike.FirstOrDefault()?.Pixels), ImageHash = hash, CapturedAt = cap.CapturedAt, Source = cap.Source,
            ScreenRect = cap.ScreenRect, LooksBlack = cap.LooksBlack,
        };
    }

    private static bool SameScreen(Scene s, CaptureResult cap)
    {
        try { return Scene.SamePixels(s.Image, cap.Image); }
        catch (Exception ex) { Core.Log.Warn("이전 장면을 비교하지 못함: " + ex.Message); return false; } // 원본 파일이 지워진 장면 때문에 새 캡처가 막히지 않게
    }

    public bool Contains(Scene s) => _scenes.Contains(s);

    /// <summary>보관 대상이면 기록에 넣는다(이미 있으면 무시). protect 는 정리에서 제외할 장면.</summary>
    public void Offer(Scene s, Scene? protect = null)
    {
        // 자동 기록을 꺼도 사용자가 직접 보관한 장면은 남긴다.
        if (!s.Kept && !(Enabled && s.EverAnnotated)) return;
        if (!_scenes.Contains(s)) _scenes.Add(s);
        s.Pixels.SetInRecall(true);
        Trim(protect ?? s);
        Changed?.Invoke();
    }

    public void Remove(Scene s)
    {
        if (!_scenes.Remove(s)) return;
        ReleasePreview(s);
        Changed?.Invoke();
    }

    private void ReleasePreview(Scene s)
    {
        if (!_scenes.Any(other => other.Pixels == s.Pixels)) s.Pixels.SetInRecall(false);
    }

    public void Clear()
    {
        foreach (var scene in _scenes) scene.Pixels.SetInRecall(false);
        _scenes.Clear();
        Baseline = null;
        Changed?.Invoke();
    }

    public long UniqueBytes()
    {
        var all = _scenes.Select(s => s.Pixels).Distinct().ToList();
        return all.Sum(p => p.RawBytes) + all.Select(p => p.Packed).OfType<byte[]>().Distinct().Sum(b => b.LongLength);
    }

    public void Trim(Scene? protect)
    {
        while (_scenes.Count > 0 && (_scenes.Count > MaxScenes || UniqueBytes() > CacheBytes))
        {
            var victim = _scenes.FirstOrDefault(s => s != protect && !s.Kept); // 직접 보관한 장면은 지우지 않는다.
            if (victim == null) break;
            _scenes.Remove(victim);
            ReleasePreview(victim);
        }
    }

    public int IndexOf(Scene s) => _scenes.IndexOf(s);
}
