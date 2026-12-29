using SnugWin.Core.PhoneScreen;
using Xunit;

namespace SnugWin.Core.Tests;

public sealed class DisplayRotationTests
{
    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task ArrivalAndReshape_KeepTheObservedOrientationAndValidateItsRegisteredStep(int rotation)
    {
        var rig = new DisplayOwnershipFixture();
        var fit = ScreenFit.Standard;
        var (pw, ph) = fit.PixelSize(fit.BaseWidth, rotation is 90 or 270);
        rig.AttachAs = target =>
        {
            var monitor = DisplayOwnershipFixture.Monitor("phone", target);
            rig.Desktop.Add(monitor with { Mode = monitor.Mode with { Width = pw, Height = ph, Rotation = rotation } });
            return monitor.DeviceName;
        };
        var svc = rig.Service();

        uint id = await svc.CreateAsync(fit);
        Assert.Equal(fit.BaseWidth, svc.WidthOf(id));
        Assert.Equal(rotation, Assert.Single(rig.Desktop).Mode.Rotation);
        Assert.Empty(rig.Removes);

        var reshaped = new ScreenFit(fit.Ratio, chosen: fit.Widths[^1]);
        Assert.True(await svc.ReshapeAsync(id, reshaped));
        Assert.Equal(reshaped.BaseWidth, svc.WidthOf(id));
        var current = Assert.Single(rig.Desktop);
        Assert.Equal(rotation, current.Mode.Rotation);
        Assert.Equal(reshaped.PixelSize(reshaped.BaseWidth, rotation is 90 or 270), (current.Mode.Width, current.Mode.Height));
        Assert.Empty(rig.Removes);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(90, false)]
    [InlineData(180, false)]
    [InlineData(270, false)]
    [InlineData(90, true)]
    [InlineData(270, true)]
    public async Task OwnedDisplay_RecognizesAndSwitchesRegisteredStepsWithoutUndoingRotation(int rotation, bool native)
    {
        var rig = new DisplayOwnershipFixture();
        rig.Desktop.Add(DisplayOwnershipFixture.Monitor("physical", primary: true));
        var fit = native ? ScreenFit.FromNativePhone(new PhoneScreenSpecData(1179, 2556), SnugWin.Core.Remote.RemoteViewport.FullScreen) : ScreenFit.Standard;
        var svc = rig.Service();
        uint id = await svc.CreateAsync(fit);
        var monitor = Assert.Single(rig.Desktop, m => m.Cherry is not null);
        bool transposed = rotation is 90 or 270;

        foreach (int width in fit.Widths)
        {
            var (pw, ph) = fit.PixelSize(width, transposed);
            var bounds = new RectD(3000, 0, pw, ph);
            monitor = monitor with
            {
                Mode = monitor.Mode with { Width = pw, Height = ph, Rotation = rotation, DpiScalePercent = 200 },
                Bounds = bounds,
                WorkArea = bounds with { Height = ph - 40 }
            };
            rig.Desktop[1] = monitor;
            Assert.Equal(width, svc.WidthOf(id));
            Assert.Equal(transposed, svc.IsTransposed(id));
            Assert.Equal(bounds, svc.BoundsOf(id));
            double scale = pw / fit.Size(width, transposed).Width;
            var area = svc.WindowAreaOf(id, withHomeBar: true)!.Value;
            Assert.Equal(ph - 40 - Math.Round(ScreenFit.HomeBarHeight(fit.Size(width, transposed)) * scale), area.Height);
            Assert.False(svc.NeedsScaleRestore(id, width));
        }

        rig.Writes.Clear();
        await svc.SetWidthAsync(id, fit.BaseWidth);
        var changed = rig.Desktop[1];
        Assert.Equal(fit.PixelSize(fit.BaseWidth, transposed), (changed.Mode.Width, changed.Mode.Height));
        Assert.Equal(rotation, changed.Mode.Rotation);
        Assert.Equal(fit.BaseWidth, svc.WidthOf(id));
        Assert.DoesNotContain("physical", rig.Writes);

        // Rotation back to natural orientation is an observation, never a SnugWin rotation request.
        var (baseW, baseH) = fit.PixelSize(fit.BaseWidth);
        rig.Desktop[1] = changed with { Mode = changed.Mode with { Width = baseW, Height = baseH, Rotation = 0 } };
        Assert.Equal(fit.BaseWidth, svc.WidthOf(id));
        Assert.False(svc.IsTransposed(id));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task OwnedDisplay_RestoresDpiWithinTheCurrentRotation(int rotation)
    {
        var rig = new DisplayOwnershipFixture();
        var svc = rig.Service();
        var fit = ScreenFit.Standard;
        uint id = await svc.CreateAsync(fit);
        var monitor = Assert.Single(rig.Desktop);
        var (pw, ph) = fit.PixelSize(fit.BaseWidth, rotation is 90 or 270);
        rig.Desktop[0] = monitor with { Mode = monitor.Mode with { Width = pw, Height = ph, Rotation = rotation, DpiScalePercent = 100 } };
        Assert.True(svc.NeedsScaleRestore(id, fit.BaseWidth));

        await svc.SetWidthAsync(id, fit.BaseWidth);

        Assert.False(svc.NeedsScaleRestore(id, fit.BaseWidth));
        Assert.Equal(rotation, rig.Desktop[0].Mode.Rotation);
        Assert.Equal((pw, ph), (rig.Desktop[0].Mode.Width, rig.Desktop[0].Mode.Height));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task PhysicalDisplay_DoesNotApplyAnOldModeAfterAnUnattributedRotation(int rotation)
    {
        var rig = new DisplayOwnershipFixture();
        var original = DisplayOwnershipFixture.Monitor("physical", primary: true);
        var rotated = original with { Mode = original.Mode with { Width = 1900, Height = 1080, Rotation = rotation } };
        rig.Desktop.Add(rotated);
        var svc = rig.Service();

        await svc.SetModeAsync(rotated.StableId, original.Mode, permanently: true);

        Assert.Empty(rig.Writes);
        Assert.Equal(rotated, Assert.Single(rig.Desktop));
    }
}
