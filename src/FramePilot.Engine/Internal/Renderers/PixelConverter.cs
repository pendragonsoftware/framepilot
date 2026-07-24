namespace FramePilot.Engine.Internal.Renderers;

internal static class PixelConverter
{
    internal static void Yuv420ToBgra(
         ReadOnlySpan<byte> yPlane,
         ReadOnlySpan<byte> uPlane,
         ReadOnlySpan<byte> vPlane,
         int width, int height,
         int yStride, int uStride, int vStride,
         Span<byte> bgraOut)
    {
        if (yStride == 0) yStride = width;
        if (uStride == 0) uStride = width / 2;
        if (vStride == 0) vStride = width / 2;

        for (int y = 0; y < height; y++)
        {
            int yRow = y * yStride;
            int uvRow = (y >> 1);
            int uBase = uvRow * uStride;
            int vBase = uvRow * vStride;

            for (int x = 0; x < width; x++)
            {
                int Y = yPlane[yRow + x] - 16; if (Y < 0) Y = 0;
                int U = uPlane[uBase + (x >> 1)] - 128;
                int V = vPlane[vBase + (x >> 1)] - 128;

                int C = 298 * Y;
                int R = (C + 409 * V + 128) >> 8;
                int G = (C - 100 * U - 208 * V + 128) >> 8;
                int B = (C + 516 * U + 128) >> 8;

                if ((uint)R > 255) R = R < 0 ? 0 : 255;
                if ((uint)G > 255) G = G < 0 ? 0 : 255;
                if ((uint)B > 255) B = B < 0 ? 0 : 255;

                int p = (y * width + x) * 4;
                bgraOut[p + 0] = (byte)B;
                bgraOut[p + 1] = (byte)G;
                bgraOut[p + 2] = (byte)R;
                bgraOut[p + 3] = 255;
            }
        }
    }

    internal static void Nv12ToBgra(
        ReadOnlySpan<byte> yPlane,
        ReadOnlySpan<byte> uvPlane,
        int width, int height,
        int yStride, int uvStride,
        Span<byte> bgraOut)
    {
        if (yStride == 0) yStride = width;
        if (uvStride == 0) uvStride = width;

        for (int y = 0; y < height; y++)
        {
            int yRow = y * yStride;
            int uvRow = (y >> 1) * uvStride;

            for (int x = 0; x < width; x++)
            {
                int Y = yPlane[yRow + x] - 16; if (Y < 0) Y = 0;

                // NV12 packs U,V,U,V... for each pair of pixels
                int uvCol = (x & ~1); // even column
                int U = uvPlane[uvRow + uvCol + 0] - 128;
                int V = uvPlane[uvRow + uvCol + 1] - 128;

                int C = 298 * Y;
                int R = (C + 409 * V + 128) >> 8;
                int G = (C - 100 * U - 208 * V + 128) >> 8;
                int B = (C + 516 * U + 128) >> 8;

                if ((uint)R > 255) R = R < 0 ? 0 : 255;
                if ((uint)G > 255) G = G < 0 ? 0 : 255;
                if ((uint)B > 255) B = B < 0 ? 0 : 255;

                int p = (y * width + x) * 4;
                bgraOut[p + 0] = (byte)B;
                bgraOut[p + 1] = (byte)G;
                bgraOut[p + 2] = (byte)R;
                bgraOut[p + 3] = 255;
            }
        }
    }
}