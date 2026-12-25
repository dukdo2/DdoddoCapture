namespace DdoddoCapture;

/// <summary>보관함에서 여러 장을 고른 목록 계산과 일괄 파일 저장. 화면 없이 시험할 수 있게 따로 둔다.</summary>
internal static class BatchFiles
{
    /// <summary>복수 복사용 임시 폴더. 복사할 때마다 비우고 새로 만든다.</summary>
    internal static string ClipboardBatchDirectory => Path.Combine(AppSettings.SettingsDir, "clipboard-batch");

    /// <summary>휠 이동 뒤의 위치. 위로 굴리면(delta &gt; 0) 이전, 아래로 굴리면 다음. 경계에서는 멈춘다. 목록이 비면 -1.</summary>
    internal static int WheelTarget(int current, int count, int delta)
    {
        if (count <= 0) return -1;
        if (current < 0) return 0;
        if (delta == 0) return Math.Min(current, count - 1);
        return Math.Clamp(current + (delta > 0 ? -1 : 1), 0, count - 1);
    }

    /// <summary>Shift+클릭 범위 선택: 기준점과 눌린 위치 사이(양 끝 포함)의 인덱스.</summary>
    internal static IReadOnlyList<int> RangeIndices(int anchor, int target, int count)
    {
        if (count <= 0) return [];
        int a = Math.Clamp(anchor, 0, count - 1), b = Math.Clamp(target, 0, count - 1);
        return Enumerable.Range(Math.Min(a, b), Math.Abs(a - b) + 1).ToList();
    }

    /// <summary>Ctrl+클릭 토글: 이미 있으면 빼고 없으면 넣은 새 인덱스 목록(오름차순).</summary>
    internal static IReadOnlyList<int> ToggleIndex(IEnumerable<int> selected, int index)
    {
        var set = new SortedSet<int>(selected);
        if (!set.Remove(index)) set.Add(index);
        return set.ToList();
    }

    /// <summary>복수 삭제 뒤 다시 고를 위치: 지운 것 중 가장 앞 위치 근처, 목록 끝을 넘지 않게.</summary>
    internal static int SelectionAfterRemoval(int firstRemovedIndex, int remainingCount)
        => remainingCount <= 0 ? -1 : Math.Clamp(firstRemovedIndex, 0, remainingCount - 1);

    /// <summary>폴더 안에서 겹치지 않는 PNG 경로를 만든다.</summary>
    internal static string UniquePath(string folder, string baseName)
    {
        var path = Path.Combine(folder, baseName + ".png");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{baseName}_{i}.png");
        return path;
    }

    /// <summary>폴더 안의 옛 PNG 를 지우고 폴더를 만든다.</summary>
    internal static void ResetDirectory(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var file in Directory.EnumerateFiles(dir, "*.png"))
        {
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// 클립보드 복사용으로 임시 폴더에 PNG 를 순서대로 저장한다. 오래된 캡처부터 01, 02 … 번호가 붙어
    /// 붙여넣는 쪽에서 촬영 순서대로 보인다.
    /// </summary>
    internal static List<string> WriteForClipboard(IEnumerable<CaptureHistoryItem> items, string dir, Func<DateTime, string> baseName)
    {
        ResetDirectory(dir);
        var paths = new List<string>();
        int n = 1;
        foreach (var item in items.OrderBy(i => i.Id))
        {
            var path = Path.Combine(dir, $"{n:00}_{baseName(item.Time)}.png");
            item.SaveTo(path);
            paths.Add(path);
            n++;
        }
        return paths;
    }

    /// <summary>고른 폴더에 PNG 를 일괄 저장한다. 같은 이름이 있으면 번호를 붙인다.</summary>
    internal static List<string> SaveAll(IEnumerable<CaptureHistoryItem> items, string folder, Func<DateTime, string> baseName)
    {
        Directory.CreateDirectory(folder);
        var paths = new List<string>();
        foreach (var item in items.OrderBy(i => i.Id))
        {
            var path = UniquePath(folder, baseName(item.Time));
            item.SaveTo(path);
            paths.Add(path);
        }
        return paths;
    }
}
