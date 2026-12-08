using System.Runtime.CompilerServices;

namespace ElasticBreath.Rendering;

/// <summary>
/// 边缘覆盖层的视觉状态枚举。
/// </summary>
public enum EdgeOverlayState
{
    Hidden,
    WorkSafe,
    Warning,
    Hard,
    RestBase,
    RestElastic,
    RestOvertime,
    Paused
}

/// <summary>
/// 边缘光晕视觉参数（颜色、透明度因子、脉冲周期、是否闪烁）。
/// </summary>
public readonly record struct EdgeOverlayVisual(
    byte R,
    byte G,
    byte B,
    double AlphaFactor,
    double PulsePeriod,
    bool Blink);

/// <summary>
/// 顶部进度条视觉参数（独立于光晕脉动，保持柔和恒定可见性）。
/// </summary>
public readonly record struct ProgressBarVisual(
    byte R,
    byte G,
    byte B,
    byte Alpha);

/// <summary>
/// 顶部进度条经过边界裁剪后的像素布局。
/// </summary>
public readonly record struct ProgressBarLayout(
    int X,
    int Y,
    int Width,
    int Height,
    int FillWidth);

/// <summary>
/// 边缘光晕与顶部进度条的纯像素渲染逻辑（premultiplied BGRA，无平台依赖）。
/// </summary>
public static class EdgeOverlayPixelRenderer
{
    /// <summary>
    /// 根据覆盖状态与休息期边缘光晕开关解析光晕视觉参数。
    /// </summary>
    public static EdgeOverlayVisual ResolveVisual(EdgeOverlayState state, bool enableRestEdgeGlow = false)
    {
        return state switch
        {
            EdgeOverlayState.Warning => new EdgeOverlayVisual(245, 138, 56, 1.0, 3.0, false),
            EdgeOverlayState.Hard => new EdgeOverlayVisual(230, 58, 58, 1.0, 1.0, false),
            EdgeOverlayState.RestBase when enableRestEdgeGlow => new EdgeOverlayVisual(67, 183, 108, 1.0, 3.0, false),
            EdgeOverlayState.RestElastic when enableRestEdgeGlow => new EdgeOverlayVisual(47, 206, 103, 1.1, 1.8, false),
            EdgeOverlayState.RestOvertime when enableRestEdgeGlow => new EdgeOverlayVisual(47, 206, 103, 1.1, 1.0, true),
            _ => default
        };
    }

    /// <summary>
    /// 根据覆盖状态解析顶部进度条颜色与恒定透明度（不随光晕脉动闪烁）。
    /// </summary>
    public static ProgressBarVisual ResolveProgressBarVisual(EdgeOverlayState state)
    {
        return state switch
        {
            EdgeOverlayState.WorkSafe => new ProgressBarVisual(58, 143, 105, 150),
            EdgeOverlayState.Warning => new ProgressBarVisual(217, 119, 36, 175),
            EdgeOverlayState.Hard => new ProgressBarVisual(201, 64, 56, 195),
            EdgeOverlayState.RestBase or EdgeOverlayState.RestElastic or EdgeOverlayState.RestOvertime
                => new ProgressBarVisual(45, 143, 135, 155),
            _ => default
        };
    }

    /// <summary>
    /// 计算脉冲与闪烁合成后的不透明度因子。
    /// </summary>
    public static double ComputeOpacityFactor(double baseAlphaFactor, double pulsePeriod, bool blink, TimeSpan elapsedSinceStart)
    {
        var factor = baseAlphaFactor;
        if (pulsePeriod > 0)
        {
            var phase = elapsedSinceStart.TotalSeconds / pulsePeriod;
            var wave = 0.5 + (0.5 * Math.Sin(phase * Math.PI * 2));
            factor *= 0.35 + (0.65 * wave);
        }

        if (blink)
        {
            var step = (int)(Math.Max(0, elapsedSinceStart.TotalMilliseconds) / 500) % 2;
            factor *= step == 0 ? 1.0 : 0.2;
        }

        return factor;
    }

    /// <summary>
    /// 按屏幕像素尺寸与 DPI 缩放计算顶部进度条的安全裁剪布局（杜绝窄屏负坐标越界）。
    /// </summary>
    public static ProgressBarLayout ComputeProgressBarLayout(int width, int height, double dpiScale, double topProgressRatio)
    {
        if (width < 16 || height <= 0)
        {
            return default;
        }

        var scale = dpiScale > 0 ? dpiScale : 1.0;
        var maxAllowedWidth = width - 16;
        var minWidth = Math.Min(80, maxAllowedWidth);
        var barWidth = Math.Clamp((int)Math.Round(360 * scale), minWidth, maxAllowedWidth);
        var barHeight = Math.Clamp((int)Math.Round(10 * scale), 1, Math.Min(24, height));
        var barY = Math.Clamp((int)Math.Round(8 * scale), 0, Math.Max(0, height - barHeight));
        var barX = Math.Max(0, (width - barWidth) / 2);
        var fillWidth = (int)Math.Round(barWidth * Math.Clamp(topProgressRatio, 0, 1));
        return new ProgressBarLayout(barX, barY, barWidth, barHeight, fillWidth);
    }

    /// <summary>
    /// 安全托管 Span 包装重载（供纯 net8.0 单元测试与托管调用方使用，无需 unsafe）。
    /// </summary>
    public static void Render(
        Span<byte> bgraBuffer, int width, int height,
        byte r, byte g, byte b, byte alpha,
        int glowThickness, bool enableEdgeGlow,
        bool showTopProgress, double topProgressRatio,
        ProgressBarVisual barVisual = default,
        double dpiScale = 1.0,
        bool clearFullBuffer = true)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var requiredBytes = (long)width * 4 * height;
        if (requiredBytes <= 0 || bgraBuffer.Length < requiredBytes)
        {
            throw new ArgumentException("BGRA buffer is smaller than width * height * 4.", nameof(bgraBuffer));
        }

        unsafe
        {
            fixed (byte* ptr = bgraBuffer)
            {
                Render(
                    ptr, width, height,
                    r, g, b, alpha,
                    glowThickness, enableEdgeGlow,
                    showTopProgress, topProgressRatio,
                    barVisual, dpiScale, clearFullBuffer);
            }
        }
    }

    /// <summary>
    /// 向 BGRA 像素缓冲绘制 premultiplied 四边镜像渐变光晕与独立的顶部进度条。
    /// </summary>
    public static unsafe void Render(
        byte* pixels, int width, int height,
        byte r, byte g, byte b, byte alpha,
        int glowThickness, bool enableEdgeGlow,
        bool showTopProgress, double topProgressRatio,
        ProgressBarVisual barVisual = default,
        double dpiScale = 1.0,
        bool clearFullBuffer = true)
    {
        if (pixels == null || width <= 0 || height <= 0)
        {
            return;
        }

        var stride = width * 4;
        var totalBytes = (long)stride * height;
        if (clearFullBuffer)
        {
            ClearBuffer(pixels, totalBytes);
        }

        var drawGlow = enableEdgeGlow && alpha > 0 && glowThickness > 0;
        if (drawGlow)
        {
            DrawEdgeGlow(pixels, width, height, r, g, b, alpha, glowThickness);
        }

        if (showTopProgress)
        {
            // 若调用方未显式传入进度条颜色，回退到光晕颜色以兼容旧调用习惯
            var effectiveBar = barVisual.Alpha > 0
                ? barVisual
                : new ProgressBarVisual(r, g, b, alpha);

            if (effectiveBar.Alpha > 0)
            {
                DrawProgressBar(
                    pixels, width, height,
                    effectiveBar.R, effectiveBar.G, effectiveBar.B, effectiveBar.Alpha,
                    topProgressRatio, dpiScale);
            }
        }
    }

    /// <summary>
    /// 使用 premultiplied over 语义绘制顶部进度条，自动裁剪边界防止越界写。
    /// </summary>
    public static unsafe void DrawProgressBar(
        byte* pixels, int width, int height,
        byte r, byte g, byte b, byte alpha, double topProgressRatio, double dpiScale = 1.0)
    {
        if (pixels == null || width <= 0 || height <= 0 || alpha == 0)
        {
            return;
        }

        var layout = ComputeProgressBarLayout(width, height, dpiScale, topProgressRatio);
        if (layout.Width <= 0 || layout.Height <= 0)
        {
            return;
        }

        var xStart = Math.Max(0, layout.X);
        var xEnd = Math.Min(width, layout.X + layout.Width);
        var fillEnd = Math.Min(xEnd, layout.X + layout.FillWidth);
        var yStart = Math.Max(0, layout.Y);
        var yEnd = Math.Min(height, layout.Y + layout.Height);

        const byte bgColor = 0x14;
        const byte bgAlpha = 0x55;
        var stride = width * 4;

        for (var y = yStart; y < yEnd; y++)
        {
            var rowOffset = y * stride;
            for (var x = xStart; x < xEnd; x++)
            {
                BlendPixel(pixels, rowOffset + (x * 4), bgColor, bgColor, bgColor, bgAlpha);
            }

            for (var x = xStart; x < fillEnd; x++)
            {
                BlendPixel(pixels, rowOffset + (x * 4), r, g, b, alpha);
            }
        }
    }

    private static unsafe void DrawEdgeGlow(byte* pixels, int width, int height, byte r, byte g, byte b, byte alpha, int glowThickness)
    {
        var t = Math.Min(glowThickness, Math.Max(width, height));
        if (t <= 0)
        {
            return;
        }

        // 预计算 1D premultiplied BGRA 梯度表（消除每像素浮点/整除），严格镜像对称：d=0 -> 1.0，d=t-1 -> 1/t
        Span<byte> alphaLut = t <= 1024 ? stackalloc byte[t] : new byte[t];
        Span<uint> bgraLut = t <= 1024 ? stackalloc uint[t] : new uint[t];
        for (var d = 0; d < t; d++)
        {
            var ratio = 1.0 - ((double)d / t);
            var a = (byte)(alpha * ratio);
            alphaLut[d] = a;
            bgraLut[d] = PackPremultipliedBgra(r, g, b, a);
        }

        var topEnd = Math.Min(t, height);
        var bottomStart = Math.Max(0, height - t);
        var leftEnd = Math.Min(t, width);
        var rightStart = Math.Max(0, width - t);
        var stride = width * 4;
        var uintPixels = (uint*)pixels;

        // 上边缘：y = 0..topEnd-1
        for (var y = 0; y < topEnd; y++)
        {
            var packed = bgraLut[y];
            var row = uintPixels + (y * width);
            for (var x = 0; x < width; x++)
            {
                row[x] = packed;
            }
        }

        // 下边缘：y = bottomStart..height-1（与上边缘严格镜像；若与上边缘重叠则走 premultiplied BlendPixel 避免硬断层）
        for (var y = bottomStart; y < height; y++)
        {
            var d = height - 1 - y;
            if (y < topEnd)
            {
                var a = alphaLut[d];
                if (a == 0)
                {
                    continue;
                }

                var rowOffset = y * stride;
                for (var x = 0; x < width; x++)
                {
                    BlendPixel(pixels, rowOffset + (x * 4), r, g, b, a);
                }
            }
            else
            {
                var packed = bgraLut[d];
                var row = uintPixels + (y * width);
                for (var x = 0; x < width; x++)
                {
                    row[x] = packed;
                }
            }
        }

        // 左边缘：x = 0..leftEnd-1（仅上下角走 BlendPixel，中间段直接写入 LUT 值）
        for (var y = 0; y < height; y++)
        {
            var inCornerRow = y < topEnd || y >= bottomStart;
            if (inCornerRow)
            {
                var rowOffset = y * stride;
                for (var x = 0; x < leftEnd; x++)
                {
                    var a = alphaLut[x];
                    if (a != 0)
                    {
                        BlendPixel(pixels, rowOffset + (x * 4), r, g, b, a);
                    }
                }
            }
            else
            {
                var row = uintPixels + (y * width);
                for (var x = 0; x < leftEnd; x++)
                {
                    row[x] = bgraLut[x];
                }
            }
        }

        // 右边缘：x = rightStart..width-1（与左边缘严格镜像；角区或左右重叠列走 BlendPixel）
        for (var y = 0; y < height; y++)
        {
            var inCornerRow = y < topEnd || y >= bottomStart;
            var rowOffset = y * stride;
            var row = uintPixels + (y * width);

            for (var x = rightStart; x < width; x++)
            {
                var d = width - 1 - x;
                if (inCornerRow || x < leftEnd)
                {
                    var a = alphaLut[d];
                    if (a != 0)
                    {
                        BlendPixel(pixels, rowOffset + (x * 4), r, g, b, a);
                    }
                }
                else
                {
                    row[x] = bgraLut[d];
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint PackPremultipliedBgra(byte r, byte g, byte b, byte a)
    {
        var pb = (uint)((b * a) / 255);
        var pg = (uint)((g * a) / 255);
        var pr = (uint)((r * a) / 255);
        return pb | (pg << 8) | (pr << 16) | ((uint)a << 24);
    }

    private static unsafe void ClearBuffer(byte* pixels, long totalBytes)
    {
        const uint maxChunk = int.MaxValue;
        long offset = 0;
        while (offset < totalBytes)
        {
            var remaining = totalBytes - offset;
            var chunk = remaining > maxChunk ? maxChunk : (uint)remaining;
            Unsafe.InitBlock(ref pixels[offset], 0, chunk);
            offset += chunk;
        }
    }

    /// <summary>
    /// 将源像素以 premultiplied over 语义叠加到目标像素，严格保持 UpdateLayeredWindow 的 AC_SRC_ALPHA 不变式。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void BlendPixel(byte* ptr, int offset, byte r, byte g, byte b, byte a)
    {
        if (a == 0)
        {
            return;
        }

        var srcR = (r * a) / 255;
        var srcG = (g * a) / 255;
        var srcB = (b * a) / 255;

        var dstA = ptr[offset + 3];
        if (dstA == 0)
        {
            ptr[offset] = (byte)srcB;
            ptr[offset + 1] = (byte)srcG;
            ptr[offset + 2] = (byte)srcR;
            ptr[offset + 3] = a;
            return;
        }

        var dstB = ptr[offset];
        var dstG = ptr[offset + 1];
        var dstR = ptr[offset + 2];

        var inv = 255 - a;
        var outA = a + ((dstA * inv) / 255);
        if (outA == 0)
        {
            return;
        }

        ptr[offset] = (byte)Math.Min(255, srcB + ((dstB * inv) / 255));
        ptr[offset + 1] = (byte)Math.Min(255, srcG + ((dstG * inv) / 255));
        ptr[offset + 2] = (byte)Math.Min(255, srcR + ((dstR * inv) / 255));
        ptr[offset + 3] = (byte)outA;
    }
}
