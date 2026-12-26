using System;
using System.Linq;
using System.Collections.Generic;
using SnugWin.Core.Config;
using SnugWin.Core.Remote;

namespace SnugWin.Core.PhoneScreen;

public sealed record FitChoice(string LogName, string DisplayName, RemoteViewport Viewport)
{
    public static readonly FitChoice FullScreen = new("full-screen", "铺满整屏", RemoteViewport.FullScreen);
    public static FitChoice From(RemoteIdentity remote) => new(remote.LogName, remote.DisplayName, remote.Viewport);
}

/// <summary>
/// Candidate remotes for per-screen aspect fitting (<c>适配远控</c>).
/// Unconfigured screens and stale/unknown remote names fall back to an explicitly named
/// default (UU远程) rather than relying on adapter registration order.
/// </summary>
public sealed record FitRemotes(
    IReadOnlyList<RemoteIdentity> All,
    RemoteIdentity Fallback)
{
    public IReadOnlyList<FitChoice> Choices { get; } = All.Select(FitChoice.From).Append(FitChoice.FullScreen).ToArray();

    public FitChoice ChoiceFor(ScreenConfig screen) =>
        screen.FitRemote == FitChoice.FullScreen.LogName ? FitChoice.FullScreen : FitChoice.From(RemoteFor(screen));

    public RemoteIdentity RemoteFor(ScreenConfig screen)
    {
        if (!string.IsNullOrWhiteSpace(screen.FitRemote))
        {
            foreach (var remote in All)
            {
                if (string.Equals(remote.LogName, screen.FitRemote, StringComparison.OrdinalIgnoreCase))
                    return remote;
            }
        }
        return Fallback;
    }

    public RemoteViewport ViewportFor(ScreenConfig screen) =>
        ChoiceFor(screen).Viewport;
}
