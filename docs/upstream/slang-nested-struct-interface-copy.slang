interface IShade { float4 shade(); }
struct Small : IShade { float a; float4 shade() { return float4(a); } }
struct Huge : IShade { float4x4 m; float4x4 n; float4 shade() { return mul(m, n[0]); } }
struct Params { IShade surface; float4 after; }
struct Outer { Params p; float4 tail; }
ConstantBuffer<Outer> gO;
[shader("fragment")]
float4 fragmentMain(float4 p : SV_Position) : SV_Target
{
    IShade s = gO.p.surface;
    if (p.x > 0.5) { Huge h; h.m = float4x4(p, p, p, p); h.n = h.m; s = h; }
    return s.shade();
}
