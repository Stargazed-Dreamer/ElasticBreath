using ElasticBreath.Rendering;
using Xunit;

namespace ElasticBreath.Tests;

/// <summary>
/// EdgeOverlayPixelRenderer 纯像素不变量测试（无 Win32/WPF 依赖）：
/// 校验 premultiplied BGRA 不变式、四边镜像对称、窄屏越界安全、WorkSafe 独立进度条与休息光晕开关。
/// </summary>
public class EdgeOverlayPixelRendererTests
{
    [Theory]
    [InlineData(EdgeOverlayState.Hidden, false, false)]
    [InlineData(EdgeOverlayState.WorkSafe, false, false)]
    [InlineData(EdgeOverlayState.Paused, false, false)]
    [InlineData(EdgeOverlayState.Warning, false, true)]
    [InlineData(EdgeOverlayState.Hard, false, true)]
    [InlineData(EdgeOverlayState.RestBase, false, false)]
    [InlineData(EdgeOverlayState.RestElastic, false, false)]
    [InlineData(EdgeOverlayState.RestOvertime, false, false)]
    [InlineData(EdgeOverlayState.RestBase, true, true)]
    [InlineData(EdgeOverlayState.RestElastic, true, true)]
    [InlineData(EdgeOverlayState.RestOvertime, true, true)]
    public void ResolveVisual_RespectsRestEdgeGlowSwitch(EdgeOverlayState state, bool enableRestGlow, bool expectGlow)
    {
        var visual = EdgeOverlayPixelRenderer.ResolveVisual(state, enableRestGlow);
        Assert.Equal(expectGlow, visual.AlphaFactor > 0);
    }

    [Theory]
    [InlineData(EdgeOverlayState.WorkSafe, true)]
    [InlineData(EdgeOverlayState.Warning, true)]
    [InlineData(EdgeOverlayState.Hard, true)]
    [InlineData(EdgeOverlayState.RestBase, true)]
    [InlineData(EdgeOverlayState.RestElastic, true)]
    [InlineData(EdgeOverlayState.RestOvertime, true)]
    [InlineData(EdgeOverlayState.Paused, false)]
    [InlineData(EdgeOverlayState.Hidden, false)]
    public void ResolveProgressBarVisual_ReturnsExpectedVisibility(EdgeOverlayState state, bool expectVisible)
    {
        var bar = EdgeOverlayPixelRenderer.ResolveProgressBarVisual(state);
        Assert.Equal(expectVisible, bar.Alpha > 0);
    }

    [Fact]
    public void Render_MaintainsPremultipliedAlphaInvariant_AcrossAllPixels()
    {
        const int w = 240;
        const int h = 140;
        var buffer = new byte[w * h * 4];
        var barVisual = EdgeOverlayPixelRenderer.ResolveProgressBarVisual(EdgeOverlayState.Warning);

        EdgeOverlayPixelRenderer.Render(
            buffer, w, h,
            r: 245, g: 138, b: 56, alpha: 180,
            glowThickness: 50, enableEdgeGlow: true,
            showTopProgress: true, topProgressRatio: 0.65,
            barVisual: barVisual, dpiScale: 1.0);

        for (var i = 0; i < buffer.Length; i += 4)
        {
            var b = buffer[i];
            var g = buffer[i + 1];
            var r = buffer[i + 2];
            var a = buffer[i + 3];
            Assert.True(b <= a && g <= a && r <= a, $"Pixel at byte {i} violated premultiplied invariant: BGRA=({b},{g},{r},{a})");
        }
    }

    [Fact]
    public void Render_EdgesAreStrictlyMirrorSymmetric_TopBottomAndLeftRight()
    {
        const int w = 200;
        const int h = 160;
        var buffer = new byte[w * h * 4];

        EdgeOverlayPixelRenderer.Render(
            buffer, w, h,
            r: 230, g: 58, b: 58, alpha: 160,
            glowThickness: 40, enableEdgeGlow: true,
            showTopProgress: false, topProgressRatio: 0);

        // 中心列上下镜像：y 与 h-1-y 完全逐字节相等
        const int midX = w / 2;
        for (var y = 0; y < h / 2; y++)
        {
            var topIdx = ((y * w) + midX) * 4;
            var botIdx = (((h - 1 - y) * w) + midX) * 4;
            Assert.Equal(buffer[topIdx], buffer[botIdx]);
            Assert.Equal(buffer[topIdx + 1], buffer[botIdx + 1]);
            Assert.Equal(buffer[topIdx + 2], buffer[botIdx + 2]);
            Assert.Equal(buffer[topIdx + 3], buffer[botIdx + 3]);
        }

        // 中心行左右镜像：x 与 w-1-x 完全逐字节相等
        const int midY = h / 2;
        for (var x = 0; x < w / 2; x++)
        {
            var leftIdx = ((midY * w) + x) * 4;
            var rightIdx = ((midY * w) + (w - 1 - x)) * 4;
            Assert.Equal(buffer[leftIdx], buffer[rightIdx]);
            Assert.Equal(buffer[leftIdx + 1], buffer[rightIdx + 1]);
            Assert.Equal(buffer[leftIdx + 2], buffer[rightIdx + 2]);
            Assert.Equal(buffer[leftIdx + 3], buffer[rightIdx + 3]);
        }
    }

    [Fact]
    public void Render_LargeThicknessOverlap_PreservesSymmetryAndPremultipliedInvariant()
    {
        // thickness(80) > height/2(50)，上下光晕与左右光晕均发生重叠
        const int w = 100;
        const int h = 100;
        var buffer = new byte[w * h * 4];

        EdgeOverlayPixelRenderer.Render(
            buffer, w, h,
            r: 245, g: 138, b: 56, alpha: 140,
            glowThickness: 80, enableEdgeGlow: true,
            showTopProgress: false, topProgressRatio: 0);

        for (var i = 0; i < buffer.Length; i += 4)
        {
            Assert.True(buffer[i] <= buffer[i + 3]);
            Assert.True(buffer[i + 1] <= buffer[i + 3]);
            Assert.True(buffer[i + 2] <= buffer[i + 3]);
        }

        // 重叠中心点仍应保持对称（左上角与右下角 alpha 一致）
        var topLeftA = buffer[3];
        var bottomRightA = buffer[(((h - 1) * w) + (w - 1)) * 4 + 3];
        Assert.Equal(topLeftA, bottomRightA);
        Assert.True(topLeftA > 140, "Corner overlap should blend both edges cleanly.");
    }

    [Fact]
    public void Render_WorkSafeProgressBar_VisibleEvenWhenGlowDisabled()
    {
        const int w = 480;
        const int h = 100;
        var buffer = new byte[w * h * 4];
        var barVisual = EdgeOverlayPixelRenderer.ResolveProgressBarVisual(EdgeOverlayState.WorkSafe);

        EdgeOverlayPixelRenderer.Render(
            buffer, w, h,
            r: 0, g: 0, b: 0, alpha: 0,
            glowThickness: 0, enableEdgeGlow: false,
            showTopProgress: true, topProgressRatio: 0.5,
            barVisual: barVisual, dpiScale: 1.0);

        var layout = EdgeOverlayPixelRenderer.ComputeProgressBarLayout(w, h, 1.0, 0.5);
        // 进度条填充区域有非零 alpha，屏幕最左下角（非进度条）为全透明
        var barMidIdx = (((layout.Y + (layout.Height / 2)) * w) + layout.X + 4) * 4;
        var cornerIdx = ((h - 1) * w) * 4;
        Assert.True(buffer[barMidIdx + 3] > 0);
        Assert.Equal(0, buffer[cornerIdx + 3]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(10, 8)]
    [InlineData(16, 12)]
    [InlineData(100, 10)]
    [InlineData(359, 40)]
    [InlineData(360, 40)]
    public void Render_NarrowOrDegenerateScreens_NeverWritesOutOfBounds(int width, int height)
    {
        const int canarySize = 64;
        const byte canary = 0xA5;
        var pixelBytes = Math.Max(0, width * height * 4);
        var backing = new byte[canarySize + pixelBytes + canarySize];
        Array.Fill(backing, canary);

        var slice = backing.AsSpan(canarySize, pixelBytes);
        var barVisual = EdgeOverlayPixelRenderer.ResolveProgressBarVisual(EdgeOverlayState.Hard);

        EdgeOverlayPixelRenderer.Render(
            slice, width, height,
            r: 230, g: 58, b: 58, alpha: 200,
            glowThickness: 80, enableEdgeGlow: true,
            showTopProgress: true, topProgressRatio: 0.8,
            barVisual: barVisual, dpiScale: 2.0);

        for (var i = 0; i < canarySize; i++)
        {
            Assert.Equal(canary, backing[i]);
            Assert.Equal(canary, backing[canarySize + pixelBytes + i]);
        }
    }
}
