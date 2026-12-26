using SnugWin.Core.PhoneScreen;
using SnugWin.Core.Remotes.CrossDesk;
using Xunit;

namespace SnugWin.Core.Tests;

public sealed class CrossDeskViewportTests
{
    [Fact]
    public void IPhoneAirPortrait_ReservesCutout()
    {
        var iPhoneAir = new PhoneScreenSpecData(1260, 2736, 420);
        Assert.Equal(850.0 / 420, ScreenFit.FromDevice(iPhoneAir, DeviceKind.Phone, ScreenOrientation.Portrait, CrossDeskRemote.Viewport).Ratio);
    }
}
