using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class NativeTrayMenuTests
{
    [TestMethod]
    public void ComputeBoundsClampsAcrossEdgesNegativeMonitorsAndDpi()
    {
        var normal = TrayMenuLayout.ComputeBounds(0, 0, 1920, 1040, 500, 500, 1.0);
        Assert.AreEqual(new TrayMenuLayout.MenuRect(500, 500 - 230, 246, 230), normal);

        // Near bottom-right corner: flips left and clamps to work area bottom.
        var bottomRight = TrayMenuLayout.ComputeBounds(0, 0, 1920, 1040, 1915, 1035, 1.0);
        Assert.AreEqual(new TrayMenuLayout.MenuRect(1915 - 246, 1035 - 230, 246, 230), bottomRight);

        // Near top-left corner: flips below cursor and clamps within work area.
        var topLeft = TrayMenuLayout.ComputeBounds(0, 0, 1920, 1040, 10, 10, 1.0);
        Assert.AreEqual(new TrayMenuLayout.MenuRect(10, 10, 246, 230), topLeft);

        // Negative monitor work area with 1.5x DPI scaling and non-client frame.
        var negMonitor = TrayMenuLayout.ComputeBounds(-1920, -1080, 1920, 1040, -10, -50, 1.5, 4, 4);
        Assert.AreEqual(369 + 4, negMonitor.Width);
        Assert.AreEqual(345 + 4, negMonitor.Height);
        Assert.IsTrue(negMonitor.X >= -1920 && negMonitor.X + negMonitor.Width <= 0);
        Assert.IsTrue(negMonitor.Y >= -1080 && negMonitor.Y + negMonitor.Height <= -40);

        // Tiny work area clamps menu size without negative coordinates.
        var tiny = TrayMenuLayout.ComputeBounds(100, 200, 150, 120, 140, 250, 2.0);
        Assert.AreEqual(new TrayMenuLayout.MenuRect(100, 200, 150, 120), tiny);

        // Degenerate zero/negative work areas and sub-1.0 scales clamp safely without throwing.
        var zeroArea = TrayMenuLayout.ComputeBounds(-500, -300, 0, 0, -490, -290, 0.5);
        Assert.AreEqual(new TrayMenuLayout.MenuRect(-500, -300, 0, 0), zeroArea);

        var negArea = TrayMenuLayout.ComputeBounds(0, 0, -10, -20, 5, 5, 1.0);
        Assert.AreEqual(new TrayMenuLayout.MenuRect(0, 0, 0, 0), negArea);

        // Fractional / high DPI (1.25x, 2.5x) and out-of-area cursor clamping.
        var dpi125 = TrayMenuLayout.ComputeBounds(0, 0, 1920, 1040, 3000, 2000, 1.25);
        Assert.AreEqual((int)System.Math.Ceiling(TrayMenuLayout.MenuWidth * 1.25), dpi125.Width);
        Assert.AreEqual((int)System.Math.Ceiling(TrayMenuLayout.MenuHeight * 1.25), dpi125.Height);
        Assert.AreEqual(1920 - dpi125.Width, dpi125.X);
        Assert.AreEqual(1040 - dpi125.Height, dpi125.Y);

        var dpi250 = TrayMenuLayout.ComputeBounds(-3840, 0, 3840, 2100, -3840, 0, 2.5);
        Assert.AreEqual(new TrayMenuLayout.MenuRect(-3840, 0, 615, 575), dpi250);
    }

    [TestMethod]
    public void HitTestItemMatchesHeaderDividerItemsAndScaling()
    {
        // Header, negative coordinates & margins
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(-5, -5, 1.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(120, 20, 1.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(3, 70, 1.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(242, 70, 1.0));

        // Exact boundary pixels at 1.0x
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(7, 48, 1.0));
        Assert.AreEqual(0, TrayMenuLayout.HitTestItem(7, 49, 1.0));
        Assert.AreEqual(1, TrayMenuLayout.HitTestItem(7, 89, 1.0));
        Assert.AreEqual(2, TrayMenuLayout.HitTestItem(7, 129, 1.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(7, 169, 1.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(7, 179, 1.0));
        Assert.AreEqual(3, TrayMenuLayout.HitTestItem(7, 180, 1.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(7, 220, 1.0));

        // 4 items and divider band
        Assert.AreEqual(0, TrayMenuLayout.HitTestItem(100, 60, 1.0));
        Assert.AreEqual(1, TrayMenuLayout.HitTestItem(100, 105, 1.0));
        Assert.AreEqual(2, TrayMenuLayout.HitTestItem(100, 150, 1.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(100, 174, 1.0));
        Assert.AreEqual(3, TrayMenuLayout.HitTestItem(100, 195, 1.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(100, 225, 1.0));

        // 1.5x and 2.0x DPI scaling
        Assert.AreEqual(0, TrayMenuLayout.HitTestItem(150, 90, 1.5));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(150, 261, 1.5));
        Assert.AreEqual(3, TrayMenuLayout.HitTestItem(150, 290, 1.5));
        Assert.AreEqual(3, TrayMenuLayout.HitTestItem(200, 390, 2.0));
        Assert.AreEqual(-1, TrayMenuLayout.HitTestItem(200, 441, 2.0));
    }

    [TestMethod]
    public void FormattingAndColorsMatchTrayMenuTokens()
    {
        Assert.AreEqual("已暂停", TrayMenuLayout.FormatHeader("Elden Ring", OutputMode.XInput, paused: true));
        Assert.AreEqual("全局默认 · 直连", TrayMenuLayout.FormatHeader(null, OutputMode.Direct, paused: false));
        Assert.AreEqual("全局默认 · 直连", TrayMenuLayout.FormatHeader("", OutputMode.Direct, paused: false));
        Assert.AreEqual("全局默认 · 直连", TrayMenuLayout.FormatHeader("   \t ", OutputMode.Direct, paused: false));
        Assert.AreEqual("测试 · 键盘", TrayMenuLayout.FormatHeader("测试", OutputMode.Keyboard, paused: false));
        Assert.AreEqual("竞速 · DS4", TrayMenuLayout.FormatHeader("竞速", OutputMode.DS4, paused: false));
        Assert.AreEqual("竞速 · DS5", TrayMenuLayout.FormatHeader("竞速", OutputMode.DS5, paused: false));
        Assert.AreEqual("竞速 · DSE", TrayMenuLayout.FormatHeader("竞速", OutputMode.DSE, paused: false));
        Assert.AreEqual("竞速 · XInput", TrayMenuLayout.FormatHeader("竞速", OutputMode.XInput, paused: false));

        Assert.AreEqual("快捷面板", TrayMenuLayout.ItemLabel(0, paused: false));
        Assert.AreEqual("完整面板", TrayMenuLayout.ItemLabel(1, paused: false));
        Assert.AreEqual("暂停转换", TrayMenuLayout.ItemLabel(2, paused: false));
        Assert.AreEqual("\uE769", TrayMenuLayout.ItemGlyph(2, paused: false));
        Assert.AreEqual("恢复运行", TrayMenuLayout.ItemLabel(2, paused: true));
        Assert.AreEqual("\uE768", TrayMenuLayout.ItemGlyph(2, paused: true));
        Assert.AreEqual("退出 D2X", TrayMenuLayout.ItemLabel(3, paused: false));
        Assert.AreEqual("", TrayMenuLayout.ItemLabel(-1, paused: false));
        Assert.AreEqual("", TrayMenuLayout.ItemLabel(4, paused: false));
        Assert.AreEqual("", TrayMenuLayout.ItemGlyph(-1, paused: false));
        Assert.AreEqual("", TrayMenuLayout.ItemGlyph(4, paused: false));

        // Dot color uses MutedGray when paused and mode label accent when active.
        Assert.AreEqual(0xFF8390A0u, TrayMenuLayout.DotColor(OutputMode.XInput, paused: true, dark: true).ToArgb());
        Assert.AreEqual(0xFF7EE9A8u, TrayMenuLayout.DotColor(OutputMode.XInput, paused: false, dark: true).ToArgb());
        Assert.AreEqual(0xFF009145u, TrayMenuLayout.DotColor(OutputMode.XInput, paused: false, dark: false).ToArgb());
        Assert.AreEqual(0xFFD199FFu, TrayMenuLayout.DotColor(OutputMode.DSE, paused: false, dark: true).ToArgb());

        // Exit hover red accent (DS4Hi / DS4DarkText).
        Assert.AreEqual(0xFFFFB9BCu, TrayMenuLayout.ExitHoverInk(dark: true).ToArgb());
        Assert.AreEqual(0xFFDF4053u, TrayMenuLayout.ExitHoverInk(dark: false).ToArgb());

        // DWM attributes: HighContrast preserves system border (0xFFFFFFFF) and disables dark mode override.
        Assert.AreEqual(1, TrayMenuLayout.DwmDarkModeValue(dark: true, highContrast: false));
        Assert.AreEqual(0, TrayMenuLayout.DwmDarkModeValue(dark: false, highContrast: false));
        Assert.AreEqual(0, TrayMenuLayout.DwmDarkModeValue(dark: true, highContrast: true));
        Assert.AreEqual(0, TrayMenuLayout.DwmDarkModeValue(dark: false, highContrast: true));
        Assert.AreEqual(0xFFFFFFFFu, TrayMenuLayout.DwmBorderColorRef(dark: true, highContrast: true));
        Assert.AreEqual(0xFFFFFFFFu, TrayMenuLayout.DwmBorderColorRef(dark: false, highContrast: true));

        // Normal border blends CapsuleSurface + CapsuleBorder and converts RGB -> COLORREF (0x00BBGGRR).
        uint darkBorder = TrayMenuLayout.DwmBorderColorRef(dark: true, highContrast: false);
        uint lightBorder = TrayMenuLayout.DwmBorderColorRef(dark: false, highContrast: false);
        Assert.AreNotEqual(0xFFFFFFFFu, darkBorder);
        Assert.AreNotEqual(darkBorder, lightBorder);
        Assert.AreEqual(0xFFE0E0E0u, TrayMenuLayout.ColorRefToArgb(0x00E0E0E0u));
        Assert.AreEqual(0xFF112233u, TrayMenuLayout.ColorRefToArgb(0x00332211u));
    }

    [TestMethod]
    public void TrayMenuRequestRoundTripsNegativeAndWideDesktopCoordinates()
    {
        var req = new TrayMenuRequest(-2500, -40000, 9876543210L);
        Assert.IsTrue(TrayMenuRequest.TryParse(req.Arguments.Split(' '), out var parsed));
        Assert.AreEqual(req, parsed);

        Assert.IsTrue(TrayMenuRequest.TryParse(["--panel=tray-menu", "--x=10", "--y=20"], out var noDeadline));
        Assert.AreEqual(new TrayMenuRequest(10, 20, 0), noDeadline);

        Assert.IsFalse(TrayMenuRequest.TryParse(["--panel=quick", "--x=10", "--y=20"], out _));
        Assert.IsFalse(TrayMenuRequest.TryParse(["--panel=tray-menu", "--x=10"], out _));
        Assert.IsFalse(TrayMenuRequest.TryParse(["--panel=tray-menu", "--x=abc", "--y=20"], out _));
    }
}
