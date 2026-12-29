using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SnugWin.Core.Support;

namespace SnugWin.Core.PhoneScreen;

public sealed record DisplayDrift(
    IReadOnlyDictionary<uint, PointD> Moves,
    IReadOnlyList<uint> Yielded)
{
    public IReadOnlyList<uint> Stranded { get; init; } = [];
    public static readonly DisplayDrift Empty = new(
        new Dictionary<uint, PointD>(),
        Array.Empty<uint>());
}

/// <summary>
/// Pure relative display layout restoration and window-following math ported from upstream v2.16.4.
/// </summary>
public static class ScreenSet
{
    /// <summary>
    /// Computes which non-Snug displays drifted out of their relative layout and should move back,
    /// skipping any move that would overlap another display or a fixed Snug display.
    /// </summary>
    public static DisplayDrift Drift(
        IReadOnlyList<OtherDisplay> was,
        IReadOnlyList<OtherDisplay> now,
        IReadOnlyList<RectD> snug,
        IReadOnlyDictionary<uint, RectD>? added = null)
    {
        var current = new Dictionary<uint, RectD>();
        foreach (var d in now)
        {
            if (d.Bounds.Width > 0 && d.Bounds.Height > 0)
                current.TryAdd(d.DisplayId, d.Bounds);
        }

        var before = new Dictionary<uint, RectD>();
        uint? zeroAnchor = null;
        foreach (var d in was)
        {
            if (d.Bounds.Width <= 0 || d.Bounds.Height <= 0 || !current.ContainsKey(d.DisplayId))
                continue;
            if (before.TryAdd(d.DisplayId, d.Bounds) && zeroAnchor is null && d.Bounds.Origin == PointD.Zero)
                zeroAnchor = d.DisplayId;
        }

        if (before.Count <= 1)
            return DisplayDrift.Empty;

        uint anchor = zeroAnchor ?? before.Keys.Min();
        if (!before.TryGetValue(anchor, out var from) || !current.TryGetValue(anchor, out var to))
            return DisplayDrift.Empty;

        double dx = to.MinX - from.MinX;
        double dy = to.MinY - from.MinY;

        var targets = new Dictionary<uint, RectD>();
        foreach (var (id, rect) in before)
        {
            if (id == anchor || current[id].Origin == PointD.Zero) continue;
            var target = rect.OffsetBy(dx, dy);
            if (current[id].Origin != target.Origin)
                targets[id] = current[id] with { X = target.X, Y = target.Y };
        }

        var layout = new Dictionary<uint, RectD>(current);
        foreach (var (id, target) in targets)
            layout[id] = target;

        var yielded = new List<uint>();
        while (targets.Count > 0)
        {
            var blocked = targets.Keys.Order().Where(id =>
                snug.Any(r => Overlaps(r, targets[id])) ||
                layout.Any(pair => pair.Key != id && Overlaps(pair.Value, targets[id])))
                .Select(id => (uint?)id).FirstOrDefault();
            if (blocked is not uint blockedId) break;
            layout[blockedId] = current[blockedId];
            targets.Remove(blockedId);
            yielded.Add(blockedId);
        }

        var moves = new Dictionary<uint, PointD>();
        if (targets.Count == 0) return new(moves, yielded);

        // A removable virtual display cannot be the only route between physical displays.
        var required = Reachable(anchor, current);
        required.UnionWith(targets.Keys);
        if (!required.IsSubsetOf(Reachable(anchor, layout)))
            return new(moves, yielded) { Stranded = targets.Keys.Order().ToArray() };

        foreach (var (id, target) in targets)
            moves.Add(id, target.Origin);
        if (added is null || added.Count == 0) return new(moves, yielded);

        var grounded = layout.Values.Concat(snug).ToList();
        var pending = added.Where(pair => !targets.Values.Any(t => Overlaps(t, pair.Value))).ToList();
        var displaced = added.Keys.ToHashSet();
        int index;
        while ((index = pending.FindIndex(pair => grounded.Any(r => Touches(r, pair.Value)))) >= 0)
        {
            grounded.Add(pending[index].Value);
            displaced.Remove(pending[index].Key);
            pending.RemoveAt(index);
        }
        var edge = grounded.OrderByDescending(r => r.MaxX).ThenBy(r => r.MinY).First();
        foreach (var id in displaced.Order())
        {
            edge = added[id] with { X = edge.MaxX, Y = edge.MinY };
            moves.Add(id, edge.Origin);
        }
        return new(moves, yielded);
    }

    private static HashSet<uint> Reachable(uint anchor, Dictionary<uint, RectD> layout)
    {
        var reached = new HashSet<uint> { anchor };
        var pending = new Queue<uint>();
        pending.Enqueue(anchor);
        while (pending.TryDequeue(out var id))
        {
            foreach (var (other, rect) in layout)
            {
                if (reached.Contains(other) || !Touches(layout[id], rect)) continue;
                reached.Add(other);
                pending.Enqueue(other);
            }
        }
        return reached;
    }

    private static bool Touches(RectD a, RectD b) =>
        ((a.MaxX == b.MinX || b.MaxX == a.MinX) && a.MinY < b.MaxY && b.MinY < a.MaxY) ||
        ((a.MaxY == b.MinY || b.MaxY == a.MinY) && a.MinX < b.MaxX && b.MinX < a.MaxX);

    public static bool Overlaps(RectD a, RectD b)
    {
        double left = Math.Max(a.MinX, b.MinX);
        double right = Math.Min(a.MaxX, b.MaxX);
        double top = Math.Max(a.MinY, b.MinY);
        double bottom = Math.Min(a.MaxY, b.MaxY);
        return right > left && bottom > top;
    }

    /// <summary>
    /// Shifts remembered window frames by the translation of the display that held their center.
    /// </summary>
    public static Dictionary<WindowKey, RectD> Following(
        IReadOnlyDictionary<WindowKey, RectD> windows,
        IReadOnlyDictionary<uint, RectD> from,
        IReadOnlyDictionary<uint, RectD> to)
    {
        var moved = new List<(RectD Was, double Dx, double Dy)>();
        foreach (var (id, was) in from)
        {
            if (was.Width <= 0 || was.Height <= 0) continue;
            if (!to.TryGetValue(id, out var now) || now.Origin == was.Origin) continue;
            moved.Add((was, now.MinX - was.MinX, now.MinY - was.MinY));
        }

        if (moved.Count == 0)
            return new Dictionary<WindowKey, RectD>(windows);

        var result = new Dictionary<WindowKey, RectD>(windows.Count);
        foreach (var (key, frame) in windows)
        {
            var center = frame.Center;
            bool shifted = false;
            foreach (var (was, dx, dy) in moved)
            {
                if (center.X >= was.MinX && center.X < was.MaxX &&
                    center.Y >= was.MinY && center.Y < was.MaxY)
                {
                    result[key] = frame.OffsetBy(dx, dy);
                    shifted = true;
                    break;
                }
            }
            if (!shifted)
                result[key] = frame;
        }

        return result;
    }

    public static Dictionary<WindowKey, RectD> FilterOutDisplay(
        IReadOnlyDictionary<WindowKey, RectD> windows,
        RectD screenBounds)
    {
        var filtered = new Dictionary<WindowKey, RectD>(windows.Count);
        foreach (var kv in windows)
        {
            if (!screenBounds.Contains(kv.Value.Center))
                filtered[kv.Key] = kv.Value;
        }
        return filtered;
    }
}

internal sealed record TopologySurroundings(
    Dictionary<WindowKey, RectD> Windows,
    IReadOnlyList<OtherDisplay> Others,
    IReadOnlyDictionary<uint, RectD> Snug);

internal static class TopologySettler
{
    internal const double TopologySettle = 1.0;

    public static async Task<TopologySurroundings> CaptureSurroundingsAsync(
        DeskEnvironment env,
        string beforeWhat,
        IReadOnlyDictionary<uint, RectD> knownSnug)
    {
        var others = env.Displays.OtherDisplays();
        Log.Info($"{beforeWhat}前别的屏：{(others.Count == 0 ? "没有" : string.Join("、", others.Select(o => $"{o.FriendlyName} {o.Mode}")))}");
        var snug = new Dictionary<uint, RectD>(knownSnug);
        foreach (var (id, bounds) in env.Displays.ActiveSnugDisplayBounds())
            snug.TryAdd(id, bounds);
        return new TopologySurroundings(await env.Windows.SnapshotAsync(), others, snug);
    }

    public static async Task SettleAsync(
        DeskEnvironment env,
        TopologySurroundings before,
        string afterWhat,
        bool permanently,
        Action? onTopologyChanging,
        Func<IReadOnlyList<RectD>> activeSnugBounds,
        WindowKey? singleExcept = null,
        IReadOnlySet<WindowKey>? extraExcludedWindows = null)
    {
        await env.Timeline.SleepAsync(TopologySettle);
        var nowMap = env.Displays.OtherDisplays().ToDictionary(o => o.DisplayId, o => o.Mode);
        var rotated = before.Others.Where(was => nowMap.TryGetValue(was.DisplayId, out var cur)
            && cur.Rotation != was.Mode.Rotation).ToList();
        var skipped = rotated.Select(d => d.DisplayId).ToHashSet();
        foreach (var was in rotated)
            Log.Warn($"{afterWhat}后显示器 {was.FriendlyName} 方向 {was.Mode.Rotation}° → {nowMap[was.DisplayId].Rotation}°，无法区分系统、远控或用户操作，保留其模式、布局和窗口位置");
        var drifted = new List<(OtherDisplay Was, DisplayModeInfo Now)>();
        foreach (var was in before.Others)
        {
            if (!nowMap.TryGetValue(was.DisplayId, out var cur))
                Log.Warn($"{afterWhat}后原显示器 {was.FriendlyName} 不在活动桌面中");
            else if (!skipped.Contains(was.DisplayId) && !cur.IsSameAs(was.Mode))
                drifted.Add((was, cur));
        }

        if (drifted.Count > 0)
        {
            Log.Info($"{afterWhat}时系统改变了其它屏幕模式，恢复中");
            onTopologyChanging?.Invoke();
            foreach (var (was, _) in drifted)
                await env.Displays.SetModeAsync(was.DisplayId, was.Mode, permanently);
            await env.Timeline.SleepAsync(TopologySettle);
        }

        // Repositioning other displays around a newly rotated physical display would also undo user layout changes.
        if (skipped.Count == 0)
            await RestorePositionsAsync(env, before, afterWhat, onTopologyChanging, activeSnugBounds);

        var wasBounds = new Dictionary<uint, RectD>();
        foreach (var o in before.Others)
            wasBounds.TryAdd(o.DisplayId, o.Bounds);
        var nowBounds = new Dictionary<uint, RectD>();
        foreach (var o in env.Displays.OtherDisplays())
            nowBounds.TryAdd(o.DisplayId, o.Bounds);
        foreach (var (id, bounds) in before.Snug)
        {
            wasBounds[id] = bounds;
            if (env.Displays.BoundsOf(id) is { } currentBounds)
                nowBounds[id] = currentBounds;
        }

        var windows = ScreenSet.Following(before.Windows, wasBounds, nowBounds);
        foreach (var was in rotated)
        {
            foreach (var (key, frame) in before.Windows)
                if (was.Bounds.Contains(frame.Center)) windows.Remove(key);
        }
        if (extraExcludedWindows is { Count: > 0 })
        {
            foreach (var ex in extraExcludedWindows)
                windows.Remove(ex);
        }
        await env.Windows.RestoreAsync(windows, singleExcept);
    }

    private static async Task RestorePositionsAsync(
        DeskEnvironment env,
        TopologySurroundings before,
        string afterWhat,
        Action? onTopologyChanging,
        Func<IReadOnlyList<RectD>> activeSnugBounds)
    {
        var others = env.Displays.OtherDisplays();
        var added = env.Displays.ActiveSnugDisplayBounds()
            .Where(pair => !before.Snug.ContainsKey(pair.Key) && pair.Value.Origin != PointD.Zero)
            .ToDictionary();
        var fixedBounds = activeSnugBounds().Except(added.Values).ToArray();
        var drift = ScreenSet.Drift(before.Others, others, fixedBounds, added);
        var names = new Dictionary<uint, string>();
        var nowOrigins = added.ToDictionary(pair => pair.Key, pair => pair.Value.Origin);
        foreach (var o in others)
        {
            names.TryAdd(o.DisplayId, o.FriendlyName);
            nowOrigins.TryAdd(o.DisplayId, o.Bounds.Origin);
        }

        if (drift.Yielded.Count > 0)
        {
            var yieldedNames = string.Join("、", drift.Yielded.Select(id => names.TryGetValue(id, out var n) ? n : $"#{id}"));
            Log.Info($"{afterWhat}时系统挪了 {yieldedNames}，摆回去会和别的屏叠上（在给 Snug 的屏让地方），不摆");
        }
        if (drift.Stranded.Count > 0)
            Log.Info($"{afterWhat}时恢复屏幕 {string.Join("、", drift.Stranded)} 会断开鼠标通路，保留系统排布");
        if (drift.Moves.Count == 0) return;

        var detail = string.Join("、", drift.Moves.OrderBy(kv => kv.Key).Select(kv =>
        {
            var name = names.TryGetValue(kv.Key, out var n) ? n : $"#{kv.Key}";
            var cur = nowOrigins.TryGetValue(kv.Key, out var pt) ? pt : PointD.Zero;
            return $"{name} ({(int)cur.X},{(int)cur.Y}) -> ({(int)kv.Value.X},{(int)kv.Value.Y})";
        }));
        Log.Info($"{afterWhat}时系统把别的屏摆到了给这组屏幕记的位置，摆回{afterWhat}前的相对位置（{detail}）");
        onTopologyChanging?.Invoke();
        if (await env.Displays.PlaceDisplaysAsync(drift.Moves))
            await env.Timeline.SleepAsync(TopologySettle);
    }
}
