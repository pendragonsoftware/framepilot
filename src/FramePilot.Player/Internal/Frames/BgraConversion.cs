namespace FramePilot.Player.Internal.Frames;

internal static class BgraConversion
{
    public static (byte[] YPlane, byte[] UVPlane) ToNv12(byte[] bgra, int width, int height)
    {
        int frameSize = width * height;
        var yPlane = new byte[frameSize];
        var uvPlane = new byte[frameSize / 2];

        for (int y = 0; y < height; y += 2)
        {
            for (int x = 0; x < width; x += 2)
            {
                int idx00 = (y * width + x) * 4;
                int idx01 = idx00 + 4;
                int idx10 = ((y + 1) * width + x) * 4;
                int idx11 = idx10 + 4;

                var (y00, u00, v00) = ToYuv(bgra, idx00);
                var (y01, u01, v01) = ToYuv(bgra, idx01);
                var (y10, u10, v10) = ToYuv(bgra, idx10);
                var (y11, u11, v11) = ToYuv(bgra, idx11);

                yPlane[y * width + x] = y00;
                yPlane[y * width + x + 1] = y01;
                yPlane[(y + 1) * width + x] = y10;
                yPlane[(y + 1) * width + x + 1] = y11;

                int uvIndex = (y / 2) * width + x;
                uvPlane[uvIndex] = Average(u00, u01, u10, u11);
                uvPlane[uvIndex + 1] = Average(v00, v01, v10, v11);
            }
        }

        return (yPlane, uvPlane);
    }

    public static (byte[] YPlane, byte[] UPlane, byte[] VPlane) ToYuv420p(byte[] bgra, int width, int height)
    {
        int frameSize = width * height;
        int chromaSize = frameSize / 4;
        var yPlane = new byte[frameSize];
        var uPlane = new byte[chromaSize];
        var vPlane = new byte[chromaSize];

        for (int y = 0; y < height; y += 2)
        {
            for (int x = 0; x < width; x += 2)
            {
                int idx00 = (y * width + x) * 4;
                int idx01 = idx00 + 4;
                int idx10 = ((y + 1) * width + x) * 4;
                int idx11 = idx10 + 4;

                var (y00, u00, v00) = ToYuv(bgra, idx00);
                var (y01, u01, v01) = ToYuv(bgra, idx01);
                var (y10, u10, v10) = ToYuv(bgra, idx10);
                var (y11, u11, v11) = ToYuv(bgra, idx11);

                yPlane[y * width + x] = y00;
                yPlane[y * width + x + 1] = y01;
                yPlane[(y + 1) * width + x] = y10;
                yPlane[(y + 1) * width + x + 1] = y11;

                int chromaIndex = (y / 2) * (width / 2) + (x / 2);
                uPlane[chromaIndex] = Average(u00, u01, u10, u11);
                vPlane[chromaIndex] = Average(v00, v01, v10, v11);
            }
        }

        return (yPlane, uPlane, vPlane);
    }

    public static void Nv12ToBgra(byte[] yPlane, byte[] uvPlane, int width, int height, byte[] dst)
    {
        for (int y = 0; y < height; y++)
        {
            int uvRow = (y / 2) * width;
            for (int x = 0; x < width; x++)
            {
                int yIndex = y * width + x;
                int uvIndex = uvRow + (x / 2) * 2;
                byte yy = yPlane[yIndex];
                byte uu = uvPlane[uvIndex];
                byte vv = uvPlane[uvIndex + 1];
                WriteBgra(dst, yIndex * 4, yy, uu, vv);
            }
        }
    }

    public static void Yuv420pToBgra(byte[] yPlane, byte[] uPlane, byte[] vPlane, int width, int height, byte[] dst)
    {
        int chromaWidth = width / 2;
        for (int y = 0; y < height; y++)
        {
            int chromaRow = (y / 2) * chromaWidth;
            for (int x = 0; x < width; x++)
            {
                int yIndex = y * width + x;
                int chromaIndex = chromaRow + (x / 2);
                byte yy = yPlane[yIndex];
                byte uu = uPlane[chromaIndex];
                byte vv = vPlane[chromaIndex];
                WriteBgra(dst, yIndex * 4, yy, uu, vv);
            }
        }
    }

    private static (byte Y, byte U, byte V) ToYuv(byte[] bgra, int index)
    {
        int b = bgra[index];
        int g = bgra[index + 1];
        int r = bgra[index + 2];

        int y = (int)(0.299 * r + 0.587 * g + 0.114 * b);
        int u = (int)(-0.168736 * r - 0.331264 * g + 0.5 * b + 128);
        int v = (int)(0.5 * r - 0.418688 * g - 0.081312 * b + 128);

        return (ClampToByte(y), ClampToByte(u), ClampToByte(v));
    }

    private static void WriteBgra(byte[] dst, int index, byte y, byte u, byte v)
    {
        double yy = y;
        double uu = u - 128;
        double vv = v - 128;

        int r = (int)(yy + 1.402 * vv);
        int g = (int)(yy - 0.344136 * uu - 0.714136 * vv);
        int b = (int)(yy + 1.772 * uu);

        dst[index] = ClampToByte(b);
        dst[index + 1] = ClampToByte(g);
        dst[index + 2] = ClampToByte(r);
        dst[index + 3] = 255;
    }

    private static byte Average(byte v0, byte v1, byte v2, byte v3)
    {
        int sum = v0 + v1 + v2 + v3;
        return (byte)(sum / 4);
    }

    private static byte ClampToByte(int value)
    {
        if (value < 0) return 0;
        if (value > 255) return 255;
        return (byte)value;
    }
}
