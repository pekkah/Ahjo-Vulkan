interface IShade
{
    float4 shade();
}

struct Textured : IShade
{
    Texture2D albedo;
    float4 shade() { return albedo.Load(int3(0, 0, 0)); }
}

struct Plain : IShade
{
    float4 color;
    float4 shade() { return color; }
}

ParameterBlock<IShade> gSurface;

[shader("fragment")]
float4 fragmentMain() : SV_Target
{
    return gSurface.shade();
}
