[anyValueSize(16)] interface IShade { float4 shade(); }
struct Plain : IShade { float value; float4 shade() { return float4(value); } }
struct Item { IShade shading; float4 tint; }
RWStructuredBuffer<Item> gItems;
RWStructuredBuffer<float4> gOutput;
[shader("compute")] [numthreads(1, 1, 1)]
void computeMain(uint3 id : SV_DispatchThreadID) { gOutput[id.x] = gItems[id.x].shading.shade(); }
