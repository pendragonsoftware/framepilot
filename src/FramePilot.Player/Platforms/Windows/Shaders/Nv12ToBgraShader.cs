using ComputeSharp;
using ComputeSharp.D2D1;

namespace FramePilot.Player.Platforms.Windows.Shaders;

[D2DInputCount(2)]
[D2DInputSimple(0)]       // Y: full-res, simple
[D2DInputComplex(1)]      // UV: half-res, custom sample
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
public readonly partial struct Nv12ToBgraShader : ID2D1PixelShader
{
    public float4 Execute()
    {
        // Pixel position in source space
        float2 pos = D2D.GetScenePosition().XY;

        // Y from input 0: A8 -> value is in .W, not .X
        float yNorm = D2D.GetInput(0).W;

        // UV from input 1: half resolution, interleaved
        float2 uvNorm = D2D.SampleInputAtPosition(1, pos / 2.0f).XY;

        // Convert to 8-bit-style values
        float Y = yNorm * 255.0f;
        float U = uvNorm.X * 255.0f - 128.0f;
        float V = uvNorm.Y * 255.0f - 128.0f;

        // Assume NV12 from ffmpeg: limited-range + BT.709 (typical for HD).
        // If your content is SD or flagged 601, swap to the 601 matrix below.

        // Limited-range:
        float yShift = Y - 16.0f;
        yShift = Hlsl.Max(yShift, 0.0f);

        // BT.709 coefficients
        float r = 1.164383f * yShift + 1.792741f * V;
        float g = 1.164383f * yShift - 0.213249f * U - 0.532909f * V;
        float b = 1.164383f * yShift + 2.112402f * U;

        float3 rgb = Hlsl.Saturate(new float3(r, g, b) / 255.0f);
        return new float4(rgb, 1.0f); // BGRA output
    }
}