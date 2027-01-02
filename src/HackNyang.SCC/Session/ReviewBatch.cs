using System;
using System.Collections.Generic;
using System.Linq;
using HackNyang.SCC.Annotation;

namespace HackNyang.SCC.Session;

// 화면 스레드에서만 확인한다. 나란히 담은 같은 제목의 두 장도 참조와 판으로 구별한다.
internal sealed class ReviewBatch(IList<Scene> scenes)
{
    private readonly (Scene Scene, int Revision, bool Excluded)[] _start =
        scenes.Select(s => (s, s.Revision, s.Excluded)).ToArray();

    internal void Publish(Action commit)
    {
        if (!_start.SequenceEqual(scenes.Select(s => (s, s.Revision, s.Excluded))))
            throw new OperationCanceledException("강의가 바뀌었습니다. 새로 검토한 뒤 내보내세요.");
        commit();
    }
}
