using ComputeSharp;
using ComputeSharp.D2D1;

namespace FramePilot.Player.Platforms.Windows.Shaders;

// YUV420p (planar):
// - Input 0: Y plane,  width x height,       A8UIntNormalized  (Y in .W)
// - Input 1: U plane, (width/2) x (height/2), A8UIntNormalized (U in .W)
// - Input 2: V plane, (width/2) x (height/2), A8UIntNormalized (V in .W)
[D2DInputCount(3)]
[D2DInputSimple(0)]       // Y: full-res, simple mapping
[D2DInputComplex(1)]      // U: half-res, custom sampling
[D2DInputComplex(2)]      // V: half-res, custom sampling
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
public readonly partial struct Yuv420pToBgraShader : ID2D1PixelShader
{
    public float4 Execute()
    {
        // Pixel position in source space (in pixels)
        float2 pos = D2D.GetScenePosition().XY;

        // Y from input 0: A8 -> value is in .W
        float yNorm = D2D.GetInput(0).W;

        // U, V are half-res: map to their coordinate space
        float2 uvPos = pos / 2.0f;

        // U from input 1: A8 -> .W
        float uNorm = D2D.SampleInputAtPosition(1, uvPos).W;

        // V from input 2: A8 -> .W
        float vNorm = D2D.SampleInputAtPosition(2, uvPos).W;

        // Convert to nominal 8-bit-style values
        float Y = yNorm * 255.0f;
        float U = uNorm * 255.0f - 128.0f;
        float V = vNorm * 255.0f - 128.0f;

        // Assume limited-range + BT.709 (common for ffmpeg NV12/YUV420p HD).
        // If your stream is SD/BT.601, swap the coefficients below.

        float yShift = Y - 16.0f;
        yShift = Hlsl.Max(yShift, 0.0f);

        // BT.709
        float r = 1.164383f * yShift + 1.792741f * V;
        float g = 1.164383f * yShift - 0.213249f * U - 0.532909f * V;
        float b = 1.164383f * yShift + 2.112402f * U;

        float3 rgb = Hlsl.Saturate(new float3(r, g, b) / 255.0f);
        return new float4(rgb, 1.0f); // BGRA output
    }
}