namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// The shader sources the suite compiles. Kept in one place so a test reads as
/// an assertion about the API rather than as a wall of HLSL.
/// </summary>
internal static class ShaderFixtures
{
    /// <summary>Every SPIR-V module starts with this magic number.</summary>
    public const uint SpirvMagic = 0x07230203;

    /// <summary>One <c>[shader("vertex")]</c> entry point, nothing else.</summary>
    public const string VertexOnly = """
        [shader("vertex")]
        float4 vertexMain(uint vertexIndex : SV_VertexID) : SV_Position
        {
            return float4(float(vertexIndex), 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>A vertex and a fragment entry point, in that declaration order.</summary>
    public const string VertexAndFragment = """
        struct VOut
        {
            float4 position : SV_Position;
            float3 color    : COLOR;
        };

        [shader("vertex")]
        VOut vertexMain(uint vertexIndex : SV_VertexID)
        {
            VOut output;
            output.position = float4(float(vertexIndex), 0.0, 0.0, 1.0);
            output.color    = float3(1.0, 0.0, 0.0);
            return output;
        }

        [shader("fragment")]
        float4 fragmentMain(VOut input) : SV_Target
        {
            return float4(input.color, 1.0);
        }
        """;

    /// <summary>
    /// References an identifier that does not exist. Slang reports
    /// <c>error[E30015]: undefined identifier</c> and — critically — signals
    /// the failure by returning a null module rather than by a result code.
    /// </summary>
    public const string SyntaxError = """
        [shader("vertex")]
        float4 vertexMain() : SV_Position
        {
            return notAThing;
        }
        """;

    /// <summary>
    /// Compiles, and produces <c>warning[E41000]: unreachable code detected</c>
    /// while doing so — the fixture for "a non-empty diagnostics blob on a
    /// successful call is a warning set, not an error".
    /// </summary>
    public const string ProducesWarning = """
        [shader("vertex")]
        float4 vertexMain() : SV_Position
        {
            return float4(1.0, 0.0, 0.0, 1.0);
            float unreachable = 2.0;
        }
        """;

    /// <summary>
    /// Deliberately wasteful, so that "the optimizer ran" is observable as a
    /// smaller module rather than inferred.
    /// </summary>
    /// <remarks>
    /// <para>Three kinds of slack an optimizer is expected to remove: a
    /// fixed-trip loop whose body folds to a constant, a chain of locals
    /// nothing reads, and two arithmetic identities. A trivial passthrough
    /// shader gives the optimizer nothing to do and emits the same words at
    /// every level — which is exactly how a silently absent
    /// <c>spirv-opt</c> passed a "valid SPIR-V at every level" assertion for a
    /// whole phase.</para>
    /// <para>Measured on <c>v2026.14.1</c> / linux-x64 with
    /// <c>slang-glslang</c> present: 317 words at
    /// <see cref="SlangOptimizationLevel.None"/>, 313 at
    /// <see cref="SlangOptimizationLevel.Default"/>, 245 at
    /// <see cref="SlangOptimizationLevel.High"/> and
    /// <see cref="SlangOptimizationLevel.Maximal"/>. With that library
    /// withheld: 317 at all four. Re-measured on <c>v2026.22</c> / win-x64
    /// with the library present: the same four counts.</para>
    /// </remarks>
    public const string RedundantVertex = """
        [shader("vertex")]
        float4 vertexMain(uint vertexIndex : SV_VertexID) : SV_Position
        {
            float4 accum = float4(0.0, 0.0, 0.0, 0.0);

            for (int i = 0; i < 8; ++i)
            {
                accum += float4(float(i), float(i) * 2.0, float(i) * 3.0, 1.0);
            }

            float deadA = accum.x * accum.y + accum.z;
            float deadB = deadA * deadA - deadA;
            float deadC = deadB * deadB + deadB * 3.0;

            float4 result = accum * float(vertexIndex);

            result = result + float4(0.0, 0.0, 0.0, 0.0);
            result = result * 1.0;

            return result;
        }
        """;

    /// <summary>
    /// A vertex-shaped function with <b>no</b> <c>[shader("…")]</c> attribute.
    /// </summary>
    /// <remarks>
    /// The legitimate use of
    /// <c>SlangModule.FindEntryPoint(string, ShaderStages)</c>: the requested
    /// stage is what lets Slang find and check a function that declares none,
    /// so <c>DefinedEntryPointCount</c> is 0 and the lookup still succeeds.
    /// </remarks>
    public const string UnattributedVertex = """
        float4 unattributedMain(uint vertexIndex : SV_VertexID) : SV_Position
        {
            return float4(float(vertexIndex), 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>A module with something worth importing: a public type and a public function.</summary>
    public const string CommonModule = """
        public struct Tint
        {
            public float4 rgba;
        };

        public float4 applyTint(Tint tint, float4 color)
        {
            return color * tint.rgba;
        }
        """;

    /// <summary>
    /// Composition fixture, module 1 of 3: shared camera state in a
    /// <c>ParameterBlock</c> plus a helper the other two call.
    /// </summary>
    public const string ComposeCommonModule = """
        public struct CameraData
        {
            public float4x4 viewProjection;
            public float4   position;
        };

        public ParameterBlock<CameraData> gCamera;

        public float4 transformPoint(float3 p)
        {
            return mul(gCamera.viewProjection, float4(p, 1.0));
        }
        """;

    /// <summary>Composition fixture, module 2 of 3: the vertex stage.</summary>
    public const string ComposeGeometryModule = """
        import composeCommon;

        public StructuredBuffer<float3> gPositions;

        [shader("vertex")]
        float4 vertexMain(uint vertexIndex : SV_VertexID) : SV_Position
        {
            return transformPoint(gPositions[vertexIndex]);
        }
        """;

    /// <summary>Composition fixture, module 3 of 3: the fragment stage.</summary>
    public const string ComposeMaterialModule = """
        import composeCommon;

        public struct MaterialParams
        {
            public float4 baseColor;
            public float  roughness;
        };

        public ParameterBlock<MaterialParams> gMaterial;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return gMaterial.baseColor * gCamera.position * gMaterial.roughness;
        }
        """;

    /// <summary>
    /// An interface-typed <c>ParameterBlock</c> with two implementations —
    /// the shape that needs a type conformance to generate code, and the shape
    /// <c>IComponentType::specialize</c> crashes on.
    /// </summary>
    public const string InterfaceSurfaceModule = """
        interface ISurface
        {
            float4 shade(float3 normal);
        };

        struct Glossy : ISurface
        {
            float4 tint;
            float4 shade(float3 normal) { return tint * float4(normal, 1.0); }
        };

        struct Matte : ISurface
        {
            float4 albedo;
            float4 shade(float3 normal) { return albedo; }
        };

        ParameterBlock<ISurface> gSurface;

        [shader("fragment")]
        float4 fragmentMain(float3 normal : NORMAL) : SV_Target
        {
            return gSurface.shade(normal);
        }
        """;

    /// <summary>
    /// An <c>interface</c> is declared and implemented, but dispatched
    /// <em>statically</em> — no interface-typed parameter anywhere.
    /// </summary>
    /// <remarks>
    /// The control for <c>SlangProgram.SpecializationParameterCount</c>: this
    /// shape reports <c>0</c>, the same as a fully concrete program, which is
    /// what makes the count worth reporting. A refusal keyed on "this program
    /// declares an interface" would reject this one for nothing.
    /// </remarks>
    public const string StaticDispatchInterfaceModule = """
        interface ISurface
        {
            float4 shade(float3 normal);
        };

        struct Glossy : ISurface
        {
            float4 tint;
            float4 shade(float3 normal) { return tint * float4(normal, 1.0); }
        };

        [shader("fragment")]
        float4 fragmentMain(float3 normal : NORMAL) : SV_Target
        {
            Glossy g;
            g.tint = float4(1.0, 1.0, 1.0, 1.0);
            return g.shade(normal);
        }
        """;

    /// <summary>Imports <c>common</c> by module name — no file system involved.</summary>
    public const string ImportsCommonModule = """
        import common;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            Tint tint;
            tint.rgba = float4(1.0, 1.0, 1.0, 1.0);
            return applyTint(tint, float4(0.5, 0.5, 0.5, 1.0));
        }
        """;

    /// <summary>
    /// The plain global-scope shape: a constant buffer, a texture, a sampler, a
    /// mutable structured buffer and a push-constant block, plus a vertex stage
    /// with two real varying inputs.
    /// </summary>
    /// <remarks>
    /// Every parameter is <em>read</em> by one of the two entry points on
    /// purpose. An unread global survives reflection but not code generation,
    /// and a test that asserts against the emitted SPIR-V would then be
    /// asserting against a module the optimizer emptied.
    /// </remarks>
    public const string ReflectionGlobals = """
        struct Xform { float4x4 mvp; };
        struct Push  { float4 tint; };

        ConstantBuffer<Xform>      gXform;
        Texture2D                  gAlbedo;
        SamplerState               gSampler;
        RWStructuredBuffer<float4> gOut;

        [[vk::push_constant]] ConstantBuffer<Push> gPush;

        struct VSIn  { float3 position : POSITION; float2 uv : TEXCOORD0; };
        struct VSOut { float4 position : SV_Position; float2 uv : TEXCOORD0; };

        [shader("vertex")]
        VSOut vertexMain(VSIn input)
        {
            VSOut output;
            output.position = mul(gXform.mvp, float4(input.position, 1.0));
            output.uv       = input.uv;
            return output;
        }

        [shader("fragment")]
        float4 fragmentMain(VSOut input) : SV_Target
        {
            gOut[0] = gPush.tint;
            return gAlbedo.Sample(gSampler, input.uv) * gPush.tint;
        }
        """;

    /// <summary>A four-element texture array — the <c>Count &gt; 1</c> case.</summary>
    public const string ReflectionTextureArray = """
        Texture2D    gMaps[4];
        SamplerState gSampler;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gMaps[0].Sample(gSampler, uv)
                 + gMaps[1].Sample(gSampler, uv)
                 + gMaps[2].Sample(gSampler, uv)
                 + gMaps[3].Sample(gSampler, uv);
        }
        """;

    /// <summary>
    /// Three unbounded (bindless) arrays in set 0, plus an ordinary set and a
    /// push-constant block — issue #176's shape.
    /// </summary>
    /// <remarks>
    /// <para>The ordinary set and the push-constant block are the point: the
    /// issue is not that an unbounded array cannot be sized, it is that one of
    /// them used to make the <em>rest</em> of the program unreflectable. Every
    /// array is indexed with <c>gPush.index</c> so nothing folds away — the
    /// fixture-file rule that an unread global survives reflection but not
    /// codegen.</para>
    /// <para>The second set is a <c>ParameterBlock</c> rather than the
    /// <c>[[vk::binding(0, 1)]] ConstantBuffer&lt;Xform&gt;</c> the plan
    /// sketched, because when this fixture was written that shape was
    /// misreported by reflection and the misreport had nothing to do with
    /// bindless arrays: a global-scope <c>ConstantBuffer&lt;T&gt;</c> carrying
    /// an explicit <c>[[vk::binding(n, space)]]</c> with <c>space &gt; 0</c> was
    /// reported at set <b>0</b> while the emitted SPIR-V decorated it
    /// <c>DescriptorSet = space</c>. That was its own defect — issue #180, now
    /// fixed, and <see cref="ReflectionExplicitSpaceConstantBuffer"/> is the
    /// fixture for that shape. <b>This one stays on the
    /// <c>ParameterBlock</c></b>: it is issue #176's fixture, it should test one
    /// thing, and its cross-check row already passes.</para>
    /// </remarks>
    public const string ReflectionBindlessArrays = """
        struct Push  { float4 tint; uint index; };
        struct Xform { float4x4 mvp; };

        Texture2D                gTextures[];
        SamplerState             gSamplers[];
        StructuredBuffer<float4> gBuffers[];

        ParameterBlock<Xform> gXform;

        [[vk::push_constant]] ConstantBuffer<Push> gPush;

        [shader("vertex")]
        float4 vertexMain(float3 position : POSITION) : SV_Position
        {
            return mul(gXform.mvp, float4(position, 1.0)) + gPush.tint;
        }

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gTextures[gPush.index].Sample(gSamplers[gPush.index], uv)
                 * gBuffers[gPush.index][0]
                 * gPush.tint;
        }
        """;

    /// <summary>
    /// A populated global scope plus two <c>ParameterBlock</c>s — the
    /// multi-descriptor-set shape a material system produces.
    /// </summary>
    public const string ReflectionTwoBlocks = """
        struct Xform { float4x4 mvp; };
        struct MatA  { float4 baseColor; };
        struct MatB  { float4 emissive;  };

        ConstantBuffer<Xform> gXform;
        Texture2D             gAlbedo;
        SamplerState          gSampler;

        ParameterBlock<MatA> gA;
        ParameterBlock<MatB> gB;

        [shader("vertex")]
        float4 vertexMain(float3 position : POSITION) : SV_Position
        {
            return mul(gXform.mvp, float4(position, 1.0));
        }

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gAlbedo.Sample(gSampler, uv) * gA.baseColor + gB.emissive;
        }
        """;

    /// <summary>
    /// Two blocks, one whose element carries ordinary data and one whose
    /// element is all resources.
    /// </summary>
    /// <remarks>
    /// The asymmetry this pins: Slang gives the first an implicit uniform
    /// buffer at binding 0 of its space and shifts its listed ranges up by one,
    /// while reporting no descriptor range for that buffer at all. The second
    /// gets no such buffer and starts at binding 0 with its first resource.
    /// </remarks>
    public const string ReflectionBlockOrdinaryData = """
        struct WithData
        {
            Texture2D    maps[4];
            SamplerState samp;
            float4       factors;
            float        roughness;
        };

        struct WithoutData
        {
            StructuredBuffer<float4> buf;
            Texture2D                tex;
            SamplerState             samp;
        };

        ParameterBlock<WithData>    gWith;
        ParameterBlock<WithoutData> gWithout;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gWith.maps[0].Sample(gWith.samp, uv) * gWith.factors * gWith.roughness
                 + gWithout.tex.Sample(gWithout.samp, uv) * gWithout.buf[0];
        }
        """;

    /// <summary>
    /// A <c>ParameterBlock</c> containing another <c>ParameterBlock</c>, behind
    /// two sibling blocks so the nesting has a non-zero base to accumulate onto.
    /// </summary>
    public const string ReflectionNestedBlock = """
        struct Xform { float4x4 mvp; };
        struct MatA  { float4 baseColor; };
        struct MatB  { float4 emissive;  };

        struct Inner
        {
            Texture2D    t;
            SamplerState s;
            float4       k;
        };

        struct Outer
        {
            ParameterBlock<Inner> inner;
            Texture2D             o;
            SamplerState          os;
            float4                tint;
        };

        ConstantBuffer<Xform> gXform;
        Texture2D             gAlbedo;
        SamplerState          gSampler;

        ParameterBlock<MatA>  gA;
        ParameterBlock<MatB>  gB;
        ParameterBlock<Outer> gNested;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gAlbedo.Sample(gSampler, uv)
                 * gA.baseColor + gB.emissive
                 + gNested.o.Sample(gNested.os, uv) * gNested.tint
                 + gNested.inner.t.Sample(gNested.inner.s, uv) * gNested.inner.k;
        }
        """;

    /// <summary>
    /// A global scope that declares <em>only</em> <c>ParameterBlock</c>s — the
    /// natural shape once a material system has put everything in a block.
    /// </summary>
    /// <remarks>
    /// The first block lands in set <b>0</b>, not set 1: "the global scope owns
    /// space 0 and blocks start at 1" is false whenever the global scope has no
    /// descriptors of its own.
    /// </remarks>
    public const string ReflectionOnlyBlocks = """
        struct MatA { float4 baseColor; };
        struct MatB { float4 emissive;  };

        ParameterBlock<MatA> gA;
        ParameterBlock<MatB> gB;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return gA.baseColor + gB.emissive;
        }
        """;

    /// <summary>
    /// Explicit <c>[[vk::binding]]</c> placing two resources in spaces 0 and 2,
    /// leaving space 1 empty.
    /// </summary>
    public const string ReflectionSparseSets = """
        [[vk::binding(3, 0)]] Texture2D    gTex;
        [[vk::binding(7, 2)]] SamplerState gSamp;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gTex.Sample(gSamp, uv);
        }
        """;

    /// <summary>
    /// A vertex entry point taking a struct of real varying inputs alongside
    /// two system values.
    /// </summary>
    /// <remarks>
    /// <c>SV_InstanceID</c> and <c>SV_VertexID</c> report parameter category
    /// <c>NONE</c> and offset 0. Emitting them as attributes would put a
    /// phantom attribute at location 0, on top of the real <c>POSITION</c>.
    /// </remarks>
    public const string ReflectionSystemValueInputs = """
        struct VSIn
        {
            float3 pos     : POSITION;
            float2 uv      : TEXCOORD0;
            float4 tangent : TANGENT;
        };

        [shader("vertex")]
        float4 vertexMain(VSIn vin, uint iid : SV_InstanceID, uint vid : SV_VertexID) : SV_Position
        {
            return float4(vin.pos, vin.uv.x) + vin.tangent * float(iid + vid);
        }
        """;

    /// <summary>A matrix-typed vertex input — OPEN-6's guard.</summary>
    public const string ReflectionMatrixVertexInput = """
        struct VSIn
        {
            float3   pos      : POSITION;
            float4x4 instance : INSTANCEXF;
        };

        [shader("vertex")]
        float4 vertexMain(VSIn vin) : SV_Position
        {
            return mul(vin.instance, float4(vin.pos, 1.0));
        }
        """;

    /// <summary>
    /// A compute entry point with a non-default <c>[numthreads]</c>, plus an
    /// annotated and an unannotated storage image.
    /// </summary>
    /// <remarks>
    /// Serves two facts at once: <c>ThreadGroupSize</c> is only observable on a
    /// compute stage, and <c>[[vk::image_format]]</c> is only observable on a
    /// mutable texture. <c>8, 4, 1</c> rather than a square group so a
    /// transposed read is visible.
    /// </remarks>
    public const string ReflectionComputeStorageImage = """
        [[vk::image_format("rgba8")]] RWTexture2D<float4> gAnnotated;
        RWTexture2D<float4>                               gPlain;

        [shader("compute")]
        [numthreads(8, 4, 1)]
        void computeMain(uint3 tid : SV_DispatchThreadID)
        {
            gAnnotated[tid.xy] = gPlain[tid.xy];
        }
        """;

    /// <summary>
    /// Issue #175's own shape: a material block with a nested struct of scalars
    /// and vectors, a matrix, and two resources that are not members.
    /// </summary>
    /// <remarks>
    /// <para>The <c>float4x4</c> is there so the matrix-layout and matrix-stride
    /// members have a subject, and the two resources are there so the
    /// "a field with zero UNIFORM size is not a member" rule has one.</para>
    /// <para><b><c>Tint</c> comes before <c>Params</c> on purpose, and moving it
    /// blinds the suite.</b> SPIR-V decorates a nested struct's members relative
    /// to that struct; <c>SlangBufferMember.Offset</c> is relative to the
    /// buffer. With <c>Params</c> at offset 0 the two conventions coincide, and
    /// <c>BufferLayout_MaterialBlock_OffsetsMatchTheEmittedSpirv</c> passes
    /// whether the walk accumulates offsets or not — verified by mutating
    /// <c>AppendMembers</c> to pass <c>baseOffset</c> instead of <c>offset</c>,
    /// which left 96/96 green. <c>Tint</c> pushes <c>Params</c> to 16 so every
    /// <c>Params.*</c> member's buffer offset differs from its SPIR-V one, and
    /// that same mutation now fails two tests —
    /// <c>BufferLayout_MaterialBlock_OffsetsMatchTheEmittedSpirv</c> and
    /// <c>BufferLayout_MaterialBlock_HasGoldenSizeAndOffsets</c>. This is issue
    /// #175's own failure mode — an assertion that cannot move — reproduced
    /// inside the test written to prevent it.</para>
    /// </remarks>
    public const string ReflectionMaterialBlock = """
        struct MaterialParams
        {
            float3 BaseColor;
            float  Roughness;
            float  Metallic;
            float2 UvScale;
            uint   Flags;
        };

        struct MaterialBlock
        {
            float4            Tint;
            MaterialParams    Params;
            float4x4          Transform;
            Texture2D<float4> BaseColorMap;
            SamplerState      Sampler;
        };

        ParameterBlock<MaterialBlock> gMaterial;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            float2 scaled = uv * gMaterial.Params.UvScale.xy;
            float4 base   = gMaterial.BaseColorMap.Sample(gMaterial.Sampler, scaled);

            float4 tinted = base
                          * gMaterial.Tint
                          * float4(gMaterial.Params.BaseColor, 1.0)
                          * gMaterial.Params.Roughness
                          * gMaterial.Params.Metallic
                          * float(gMaterial.Params.Flags);

            return mul(gMaterial.Transform, tinted);
        }
        """;

    /// <summary>
    /// <see cref="ReflectionMaterialBlock"/>, character-for-character, except
    /// that <c>UvScale</c> is a <c>float4</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>This is the fault-sweep mutation from issue #175, kept as a
    /// fixture.</b> Widening that one member changes the block's size and every
    /// member offset after it, and when the issue was filed <em>no assertion in
    /// a 97-test reflection suite moved</em> — the change was structurally
    /// unobservable through this API.</para>
    /// <para><c>BufferLayout_WideningAMember_ChangesSizeAndSubsequentOffsets</c>
    /// compiles both and asserts the two layouts differ. That test cannot be
    /// made green by editing a constant, which is the point of keeping a second
    /// copy of a shader that is otherwise identical.</para>
    /// </remarks>
    public const string ReflectionMaterialBlockWidened = """
        struct MaterialParams
        {
            float3 BaseColor;
            float  Roughness;
            float  Metallic;
            float4 UvScale;
            uint   Flags;
        };

        struct MaterialBlock
        {
            float4            Tint;
            MaterialParams    Params;
            float4x4          Transform;
            Texture2D<float4> BaseColorMap;
            SamplerState      Sampler;
        };

        ParameterBlock<MaterialBlock> gMaterial;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            float2 scaled = uv * gMaterial.Params.UvScale.xy;
            float4 base   = gMaterial.BaseColorMap.Sample(gMaterial.Sampler, scaled);

            float4 tinted = base
                          * gMaterial.Tint
                          * float4(gMaterial.Params.BaseColor, 1.0)
                          * gMaterial.Params.Roughness
                          * gMaterial.Params.Metallic
                          * float(gMaterial.Params.Flags);

            return mul(gMaterial.Transform, tinted);
        }
        """;

    /// <summary>
    /// Issue #180's own module: a global-scope <c>ConstantBuffer&lt;T&gt;</c>
    /// carrying an explicit <c>[[vk::binding(0, 1)]]</c>, beside a texture and a
    /// sampler in space 0.
    /// </summary>
    /// <remarks>
    /// Measured on <c>v2026.14.1</c> / win-x64, the emitted SPIR-V decorates
    /// <c>gAlbedo (0,0)</c>, <c>gSampler (0,1)</c> and <c>gXform (1,0)</c>.
    /// Before #180 reflection reported <b>two bindings at <c>(0,0)</c></b> — the
    /// texture and the constant buffer — no set 1 at all, and the texture
    /// renamed <c>gXform</c>, because the mis-keyed buffer overwrote it in the
    /// binding-range facts dictionary.
    /// </remarks>
    public const string ReflectionExplicitSpaceConstantBuffer = """
        struct Xform { float4x4 mvp; };

        [[vk::binding(0, 0)]] Texture2D<float4>     gAlbedo;
        [[vk::binding(1, 0)]] SamplerState          gSampler;
        [[vk::binding(0, 1)]] ConstantBuffer<Xform> gXform;

        [shader("vertex")]
        float4 vertexMain(float3 position : POSITION) : SV_Position
        {
            return mul(gXform.mvp, float4(position, 1.0));
        }

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gAlbedo.Sample(gSampler, uv) * gXform.mvp[0];
        }
        """;

    /// <summary>
    /// The same defect where a descriptor-set record for space 1
    /// <b>already exists</b>: a texture is declared at
    /// <c>[[vk::binding(0, 1)]]</c> and the constant buffer at
    /// <c>[[vk::binding(1, 1)]]</c> is still emitted into space 0's record.
    /// </summary>
    /// <remarks>
    /// This is what proves the defect is not "Slang forgot to make a set
    /// record". Measured before #180: <c>(0,1)</c> was reported twice — once as
    /// the sampler and once as the constant buffer, both named
    /// <c>gSampler</c> — while <c>gOther</c> at <c>(1,0)</c> was correct.
    /// </remarks>
    public const string ReflectionExplicitSpaceMixed = """
        struct Xform { float4x4 mvp; };

        [[vk::binding(0, 0)]] Texture2D<float4>     gAlbedo;
        [[vk::binding(1, 0)]] SamplerState          gSampler;
        [[vk::binding(0, 1)]] Texture2D<float4>     gOther;
        [[vk::binding(1, 1)]] ConstantBuffer<Xform> gXform;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gAlbedo.Sample(gSampler, uv)
                 * gOther.Sample(gSampler, uv)
                 * gXform.mvp[0];
        }
        """;

    /// <summary>
    /// Two constant buffers in two distinct non-zero spaces — the shape where
    /// the defect loses a whole binding rather than merely misplacing it.
    /// </summary>
    /// <remarks>
    /// Before #180 both folded to <c>(0,0)</c> and reflection reported the
    /// <em>same</em> binding twice, both named <c>gB</c>: <c>gA</c> was
    /// unrecoverable through the API entirely, and so was its buffer layout.
    /// The two members are named differently on purpose so
    /// <c>TryGetBufferLayout</c> can tell which buffer it returned.
    /// </remarks>
    public const string ReflectionExplicitSpaceTwoConstantBuffers = """
        struct A { float4 a; };
        struct B { float4 b; };

        [[vk::binding(0, 1)]] ConstantBuffer<A> gA;
        [[vk::binding(0, 2)]] ConstantBuffer<B> gB;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return gA.a + gB.b;
        }
        """;

    /// <summary>
    /// The same defect one level deeper: a <c>ConstantBuffer&lt;T&gt;</c> inside
    /// a plain struct global — not a <c>ParameterBlock</c> — placed at
    /// <c>[[vk::binding(0, 1)]]</c>.
    /// </summary>
    /// <remarks>
    /// <para>SPIR-V decorates <c>gAlbedo (0,0)</c>, <c>gBundle.tex (1,0)</c> and
    /// <c>gBundle.cb (1,1)</c>; before #180 the constant buffer keyed to
    /// <c>(0,1)</c>.</para>
    /// <para><b>This is the fixture that pins the span rule</b> of
    /// <c>CollectSpaceCorrections</c>: <c>gBundle</c> is one field owning
    /// <em>two</em> binding ranges, so a correction that only ever looked at
    /// <c>getFieldBindingRangeOffset(f)</c> itself would repair <c>tex</c> and
    /// leave <c>cb</c> behind.</para>
    /// </remarks>
    public const string ReflectionExplicitSpaceStructGlobal = """
        struct Xform { float4x4 mvp; };

        struct Bundle
        {
            Texture2D<float4>     tex;
            ConstantBuffer<Xform> cb;
        };

        [[vk::binding(0, 1)]] Bundle            gBundle;
        [[vk::binding(0, 0)]] Texture2D<float4> gAlbedo;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return gBundle.tex.Load(int3(0, 0, 0)) * gBundle.cb.mvp[0] * gAlbedo.Load(int3(0, 0, 0));
        }
        """;

    /// <summary>
    /// Issue #180's second shape: <b>loose global uniform data</b> beside an
    /// explicitly-bound texture and constant buffer.
    /// </summary>
    /// <remarks>
    /// <para><c>float4 gTint;</c> is the whole trigger. With it,
    /// <c>spReflection_getGlobalParamsTypeLayout</c> returns a
    /// <c>SLANG_TYPE_KIND_CONSTANT_BUFFER</c> wrapper instead of a struct, whose
    /// descriptor-set records list the element's ranges plus an implicit buffer
    /// at a bogus index offset. Deleting that one line — or moving it into an
    /// explicit <c>ConstantBuffer&lt;Tint&gt;</c> — returns the scope to
    /// <c>SLANG_TYPE_KIND_STRUCT</c>, which is why
    /// <see cref="ReflectionExplicitSpaceConstantBuffer"/> was unaffected.</para>
    /// <para>Measured on <c>v2026.14.1</c> / win-x64, the emitted SPIR-V
    /// decorates <c>gAlbedo (0,0)</c>, <c>globalParams (0,1)</c> and
    /// <c>gXform (1,0)</c>. Before the unwrap, reflection reported <b>three
    /// bindings all at slot 0 of set 0</b>, all with an empty <c>Name</c>, and no
    /// set 1 at all.</para>
    /// </remarks>
    public const string ReflectionLooseGlobalsWithExplicitSpace = """
        struct Xform { float4x4 mvp; };

        float4 gTint;

        [[vk::binding(0, 0)]] Texture2D<float4>     gAlbedo;
        [[vk::binding(0, 1)]] ConstantBuffer<Xform> gXform;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return gAlbedo.Load(int3(0, 0, 0)) * gXform.mvp[0] * gTint;
        }
        """;

    /// <summary>
    /// The degenerate control: the constant-buffer wrapper with nothing else in
    /// it.
    /// </summary>
    /// <remarks>
    /// SPIR-V puts <c>globalParams</c> at <c>(0,0)</c>, which is where reflection
    /// reported it <em>by accident</em> before the unwrap — the wrapper's own
    /// index offset is 0 in every shape, and here 0 happens to be right. So this
    /// fixture's assertion is carried by the <b>buffer layout</b>: two members,
    /// <c>gTint</c> at offset 0 and <c>gScale</c> at 16. That asymmetry is
    /// deliberate — it is what proves the sibling tests assert the slot Slang
    /// reports rather than a constant.
    /// </remarks>
    public const string ReflectionLooseGlobalsOnly = """
        float4 gTint;
        float  gScale;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return gTint * gScale;
        }
        """;

    /// <summary>
    /// Proof that the wrapper defect has nothing to do with
    /// <c>[[vk::binding]]</c>: <b>no explicit space anywhere</b>.
    /// </summary>
    /// <remarks>
    /// <para>Measured on <c>v2026.14.1</c> / win-x64:
    /// <c>globalParams (0,0)</c>, <c>gAlbedo (0,1)</c>, <c>gSampler (0,2)</c>.
    /// <b>The implicit buffer takes slot 0 and pushes the resources up</b>
    /// whenever nothing is explicitly bound there — the opposite of
    /// <see cref="ReflectionLooseGlobalsWithExplicitSpace"/>, where
    /// <c>[[vk::binding(0, 0)]]</c> pins the texture to 0 and the implicit buffer
    /// lands at 1. Verified independent of declaration order: moving
    /// <c>float4 gTint;</c> below the two resources changes nothing.</para>
    /// <para>So this fixture's discriminating assertion is <b>not</b> the
    /// implicit buffer's slot — before the unwrap, reflection reported it at
    /// <c>(0,0)</c>, which is where it belongs. What was broken here is
    /// everything else: the wrapper's records gave three bindings all at slot 0,
    /// all unnamed, so the texture and the sampler collided on top of it. That is
    /// what makes this the fixture proving the wrapper defect is independent of
    /// <c>[[vk::binding]]</c> — any module with loose global uniform data and at
    /// least one resource was affected, not just issue #180's original
    /// explicit-space shape.</para>
    /// </remarks>
    public const string ReflectionLooseGlobalsNoExplicitBinding = """
        float4 gTint;

        Texture2D    gAlbedo;
        SamplerState gSampler;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gAlbedo.Sample(gSampler, uv) * gTint;
        }
        """;

    /// <summary>
    /// The combined shape: loose global uniform data <b>and</b> a
    /// <c>ParameterBlock</c>.
    /// </summary>
    /// <remarks>
    /// <para>The one combination worth a fixture of its own, because it is where
    /// the two mechanisms could interact: unwrapping changes what the top-level
    /// <c>Walk</c> is handed, while a block's set number comes from an offset
    /// accumulated <em>separately</em>, on the sub-object range's variable layout.
    /// A wrapper that shifted the element's own indices — the way a block's
    /// implicit buffer shifts its listed ranges — would show up here as the block
    /// landing in the wrong set.</para>
    /// <para>Measured on <c>v2026.14.1</c> / win-x64, the emitted SPIR-V
    /// decorates <c>globalParams (0,0)</c>, <c>gAlbedo (0,1)</c> and the block's
    /// implicit uniform buffer <c>gXform (1,0)</c>. <b>Two implicit buffers, in
    /// two sets, placed by two different rules</b> — the global one at the slot
    /// <c>getGlobalParamsVarLayout</c> reports (here 0, because nothing is
    /// explicitly bound there), the block's at slot 0 of its own space by
    /// construction — and neither displaces the other. The block still lands in
    /// set 1: unwrapping the global scope does not disturb the sub-object range
    /// offset the block's set number accumulates from.</para>
    /// </remarks>
    public const string ReflectionLooseGlobalsWithParameterBlock = """
        struct Xform { float4x4 mvp; };

        float4 gTint;

        Texture2D<float4> gAlbedo;

        ParameterBlock<Xform> gXform;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return gAlbedo.Load(int3(0, 0, 0)) * gXform.mvp[0] * gTint;
        }
        """;

    /// <summary>
    /// Issue #183's shape: a zero-length resource array, with two ordinary
    /// resources behind it so the slot it reserves is observable.
    /// </summary>
    /// <remarks>
    /// <para>Measured on <c>v2026.14.1</c> / win-x64: reflection reports
    /// <c>(0,0) gTex Fixed(0)</c>, <c>(0,1) gSampler Fixed(1)</c> and
    /// <c>(0,2) gReal Fixed(1)</c>, while the emitted SPIR-V decorates only
    /// <c>(0,1)</c> and <c>(0,2)</c> — Slang emits no variable for the empty
    /// array.</para>
    /// <para><b>Deleting the array entirely moves <c>gSampler</c> to 0 and
    /// <c>gReal</c> to 1.</b> That is what makes <c>gTex[0]</c> a reserved slot
    /// rather than a non-event, and it is why the two other resources are in the
    /// fixture at all: without them nothing would distinguish "the binding
    /// number was consumed" from "the declaration vanished".</para>
    /// </remarks>
    public const string ReflectionZeroLengthArray = """
        Texture2D    gTex[0];
        SamplerState gSampler;
        Texture2D    gReal;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gReal.Sample(gSampler, uv);
        }
        """;

    /// <summary>
    /// <see cref="ReflectionZeroLengthArray"/>, character-for-character, except
    /// that the length comes from a constant.
    /// </summary>
    /// <remarks>
    /// <para>This is <c>Texture2D gMaps[NUM_MAPS];</c> with <c>NUM_MAPS = 0</c> —
    /// generated or parameterized shader code, not a typo. Measured on
    /// <c>v2026.14.1</c> / win-x64, reflection reports the identical three
    /// bindings, so the shape is reachable without anyone typing <c>[0]</c>.
    /// That is what makes issue #183 worth a fix rather than a note.</para>
    /// <para>Kept as a near-duplicate on purpose, for the same reason
    /// <see cref="ReflectionMaterialBlockWidened"/> is: the claim is about two
    /// spellings producing the same reflection, and only two shaders can carry
    /// it.</para>
    /// </remarks>
    public const string ReflectionZeroLengthArrayFromConstant = """
        static const int N = 0;
        Texture2D        gTex[N];
        SamplerState     gSampler;
        Texture2D        gReal;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gReal.Sample(gSampler, uv);
        }
        """;

    /// <summary>
    /// The degenerate set: a zero-length array and nothing else.
    /// </summary>
    /// <remarks>
    /// Measured on <c>v2026.14.1</c> / win-x64: reflection reports one set with
    /// one binding, <c>(0,0) gTex Fixed(0)</c>, and the emitted SPIR-V decorates
    /// <b>nothing</b>. Vulkan's layout for that set has zero bindings, and
    /// <c>Device.CreateDescriptorSetLayout</c> makes one from an empty
    /// <c>Bindings</c> span (<c>src/Ahjo.Vulkan/Lifecycle/Device.cs</c>, issue
    /// #191) — so <c>MapBindings</c> returns an empty array here rather than
    /// refusing. Deliberately <b>not</b> a row in
    /// <c>Reflection_CoversEverySetAndBinding_TheSpirvDecorates</c>: with no
    /// decoration to iterate, that theory would assert nothing at all.
    /// </remarks>
    public const string ReflectionZeroLengthArrayOnly = """
        Texture2D gTex[0];

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return float4(1.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>
    /// One dead set beside a live one: the zero-length array takes a space of
    /// its own.
    /// </summary>
    /// <remarks>
    /// Measured on <c>v2026.14.1</c> / win-x64: reflection reports
    /// <c>(0,0) gReal</c>, <c>(0,1) gSampler</c> and <c>(1,0) gTex Fixed(0)</c>,
    /// and the emitted SPIR-V decorates <c>(0,0)</c> and <c>(0,1)</c>. So one
    /// dead array does not make the program unmappable — only the set that
    /// consists entirely of dead arrays, which is the #176 consistency claim.
    /// The explicit space also shows #180's <c>CollectSpaceCorrections</c> is
    /// unaffected by a zero count: the binding is keyed to set 1, its declared
    /// space.
    /// </remarks>
    public const string ReflectionZeroLengthArrayInOwnSet = """
        [[vk::binding(0, 1)]] Texture2D gTex[0];

        Texture2D    gReal;
        SamplerState gSampler;

        [shader("fragment")]
        float4 fragmentMain(float2 uv : TEXCOORD0) : SV_Target
        {
            return gReal.Sample(gSampler, uv);
        }
        """;

    /// <summary>
    /// Two modules each declaring a push-constant block — OPEN-5's guard.
    /// Module 1 of 2.
    /// </summary>
    public const string ReflectionPushConstantA = """
        public struct PushA { public float4 tint; };

        [[vk::push_constant]] public ConstantBuffer<PushA> gPushA;

        [shader("vertex")]
        float4 vertexMain(float3 position : POSITION) : SV_Position
        {
            return float4(position, 1.0) + gPushA.tint;
        }
        """;

    /// <summary>Two push-constant blocks — module 2 of 2.</summary>
    public const string ReflectionPushConstantB = """
        public struct PushB { public float2 scale; };

        [[vk::push_constant]] public ConstantBuffer<PushB> gPushB;

        [shader("fragment")]
        float4 fragmentMain() : SV_Target
        {
            return float4(gPushB.scale, 0.0, 1.0);
        }
        """;

    /// <summary>
    /// Non-square matrices in std430 are what separate the two stride
    /// derivations; a std140 constant buffer reports 16 either way and cannot.
    /// </summary>
    public const string MatrixLayouts = """
        struct MatrixElem
        {
            float2x3 m23;
            float2x4 m24;
            float3x2 m32;
            float4x4 m44;
            row_major    float2x4 rowQualified;
            column_major float2x4 colQualified;
            float tail;
        };
        StructuredBuffer<MatrixElem> gElems;
        RWStructuredBuffer<float> gOut;
        [shader("compute")]
        [numthreads(1, 1, 1)]
        void computeMain()
        {
            MatrixElem e = gElems[0];
            gOut[0] = e.m23[1][2] + e.m24[1][3] + e.m32[2][1] + e.m44[3][3]
                    + e.rowQualified[1][3] + e.colQualified[1][3] + e.tail;
        }
        """;

    /// <summary>
    /// A struct inheriting a struct: an error under Slang 2026
    /// (<c>E30811</c>), a warning before it (<c>E30816</c>).
    /// </summary>
    public const string StructInheritance = """
        struct Base
        {
            float a;
        };

        struct Derived : Base
        {
            float b;
        };

        RWStructuredBuffer<float> gOut;

        [shader("compute")]
        [numthreads(1, 1, 1)]
        void computeMain()
        {
            Derived value;
            value.a = 1.0;
            value.b = 2.0;
            gOut[0] = value.a + value.b;
        }
        """;

    /// <summary>
    /// A library function with no <c>public</c>: visible to an importer only
    /// when this module compiles under the legacy rules.
    /// </summary>
    public const string HelperWithoutPublic = """
        float helper() { return 1.0; }
        """;

    /// <summary>Imports <c>helperLib</c> and calls its <c>helper()</c>.</summary>
    public const string HelperCaller = """
        import helperLib;

        RWStructuredBuffer<float> gOut;

        [shader("compute")]
        [numthreads(1, 1, 1)]
        void computeMain()
        {
            gOut[0] = helper();
        }
        """;

    /// <summary>
    /// A ray-query compute entry point — the one shader shape that needs a
    /// target capability the default <c>spirv_1_5</c> profile does not carry.
    /// Compiles either way; without <c>spvRayQueryKHR</c> in
    /// <see cref="SlangSessionDescription.Capabilities"/> Slang upgrades the
    /// profile itself and says so (E41012).
    /// </summary>
    public const string RayQueryCompute = """
        [[vk::binding(0, 0)]] RaytracingAccelerationStructure scene;
        [[vk::binding(1, 0)]] RWTexture2D<float4> output;

        [shader("compute")]
        [numthreads(8, 8, 1)]
        void computeMain(uint3 tid : SV_DispatchThreadID)
        {
            RayDesc ray;
            ray.Origin    = float3(tid.x / 64.0, tid.y / 64.0, -1.0);
            ray.Direction = float3(0.0, 0.0, 1.0);
            ray.TMin      = 0.001;
            ray.TMax      = 100.0;

            RayQuery<RAY_FLAG_FORCE_OPAQUE> q;
            q.TraceRayInline(scene, RAY_FLAG_NONE, 0xFF, ray);
            q.Proceed();

            float hit = q.CommittedStatus() == COMMITTED_TRIANGLE_HIT ? 1.0 : 0.0;
            output[tid.xy] = float4(hit, hit, hit, 1.0);
        }
        """;

    // The pieces the resource-conformance fixtures below are assembled from, so
    // that every fixture declaring one of these implementations declares the
    // same one (issue #255).

    private const string ResourceSurfaceInterface = """
        interface ISurface
        {
            float4 shade(float3 normal, float2 uv);
        };
        """;

    private const string ResourceGlossy = """
        struct Glossy : ISurface
        {
            float4 tint;
            Texture2D albedo;
            SamplerState samp;
            float4 shade(float3 normal, float2 uv) { return tint * albedo.Sample(samp, uv) * float4(normal, 1.0); }
        };
        """;

    private const string ResourceLayered = """
        struct Layered : ISurface
        {
            float4 tint;
            Texture2D baseColor;
            Texture2D detail;
            Texture2D mask;
            SamplerState samp;
            float4 shade(float3 normal, float2 uv)
            {
                return tint * lerp(baseColor.Sample(samp, uv), detail.Sample(samp, uv), mask.Sample(samp, uv).r) * float4(normal, 1.0);
            }
        };
        """;

    private const string ResourceMatte = """
        struct Matte : ISurface
        {
            float4 albedo;
            float4 shade(float3 normal, float2 uv) { return albedo * float4(uv, 0.0, 1.0); }
        };
        """;

    private const string SurfaceFragmentEntry = """
        [shader("fragment")]
        float4 fragmentMain(float3 normal : NORMAL, float2 uv : TEXCOORD0) : SV_Target
        {
            return gSurface.shade(normal, uv);
        }
        """;

    private const string InterfaceSurfaceBlockAndEntry =
        "ParameterBlock<ISurface> gSurface;\n\n" + SurfaceFragmentEntry;

    /// <summary>
    /// An interface-typed <c>ParameterBlock</c> with two resource-carrying
    /// implementations (<c>Glossy</c>, <c>Layered</c>) and one plain-data one
    /// (<c>Matte</c>). Pins where the refusal lands for each conformance set:
    /// this package's guard for one resource-carrying type, Slang's
    /// <c>E41014</c> for two, and a valid module for <c>Matte</c> alone (#255).
    /// </summary>
    public const string InterfaceResourceSurfaceModule =
        ResourceSurfaceInterface + "\n\n"
        + ResourceGlossy + "\n\n"
        + ResourceLayered + "\n\n"
        + ResourceMatte + "\n\n"
        + InterfaceSurfaceBlockAndEntry;

    /// <summary>
    /// An implementation that declares resources and never reads them. Pins that
    /// the guard follows the emitted cast rather than the field list: refused
    /// unoptimized, valid once the optimizer removes the cast (#255).
    /// </summary>
    public const string InterfaceUnusedResourceModule =
        ResourceSurfaceInterface + "\n\n"
        + """
        struct Unused : ISurface
        {
            float4 tint;
            Texture2D albedo;
            SamplerState samp;
            float4 shade(float3 normal, float2 uv) { return tint * float4(normal, 1.0); }
        };
        """ + "\n\n"
        + InterfaceSurfaceBlockAndEntry;

    /// <summary>
    /// A <c>dyn interface</c> with a resource-carrying implementation. Pins that
    /// <c>dyn</c> makes Slang refuse the opaque member at load, <c>E33080</c>
    /// (#255).
    /// </summary>
    public const string DynInterfaceResourceModule =
        "dyn " + ResourceSurfaceInterface + "\n\n"
        + ResourceGlossy + "\n\n"
        + InterfaceSurfaceBlockAndEntry;

    /// <summary>
    /// The concrete alternative to an interface-typed block: three bindings that
    /// reflection and the emitted SPIR-V agree on (#255).
    /// </summary>
    public const string ConcreteGlossyBlockModule =
        ResourceSurfaceInterface + "\n\n"
        + ResourceGlossy + "\n\n"
        + "ParameterBlock<Glossy> gSurface;\n\n"
        + SurfaceFragmentEntry;

    /// <summary>
    /// <see cref="ConcreteGlossyBlockModule"/> with three textures: five
    /// bindings (#255).
    /// </summary>
    public const string ConcreteLayeredBlockModule =
        ResourceSurfaceInterface + "\n\n"
        + ResourceLayered + "\n\n"
        + "ParameterBlock<Layered> gSurface;\n\n"
        + SurfaceFragmentEntry;

    /// <summary>
    /// Link-time alternative, module 1 of 3: the interface the other two share
    /// (#255).
    /// </summary>
    public const string LinkTimeContractModule = """
        module surfaceContract;

        public interface ISurface { float4 shade(float3 normal, float2 uv); };
        """;

    /// <summary>
    /// Link-time alternative, module 2 of 3: the shader, written against a type
    /// it does not define (#255).
    /// </summary>
    public const string LinkTimeConsumerModule =
        """
        module surfaceConsumer;

        import surfaceContract;

        extern struct Surface : ISurface;
        """ + "\n\n"
        + "ParameterBlock<Surface> gSurface;\n\n"
        + SurfaceFragmentEntry;

    /// <summary>
    /// Link-time alternative, module 3 of 3: a resource-carrying implementation
    /// exported as the consumer's <c>Surface</c> (#255).
    /// </summary>
    public const string LinkTimeImplementationModule = """
        module surfaceImplementation;

        import surfaceContract;

        public struct Glossy : ISurface
        {
            public float4 tint;
            public Texture2D albedo;
            public SamplerState samp;
            public float4 shade(float3 normal, float2 uv) { return tint * albedo.Sample(samp, uv) * float4(normal, 1.0); }
        };

        export public struct Surface : ISurface = Glossy;
        """;

    /// <summary>
    /// A plain-data implementation larger than 16 bytes behind an interface that
    /// declares <c>[anyValueSize(48)]</c>. Pins that, for this shape, the
    /// reflected block size is the emitted one (#255). The equality does not hold
    /// for every <c>N</c> and placement.
    /// </summary>
    public const string SizedPayloadSurfaceModule =
        "[anyValueSize(48)]\n"
        + ResourceSurfaceInterface + "\n\n"
        + """
        struct Wide : ISurface
        {
            float4 tint;
            float4 a;
            float4 b;
            float4 shade(float3 normal, float2 uv) { return tint * a * b; }
        };
        """ + "\n\n"
        + InterfaceSurfaceBlockAndEntry;

    // ---- Interface values in buffers (issue #255, design spec E11 / E12) ----

    /// <summary>
    /// A fragment shader reading one interface value through the buffer shape
    /// <paramref name="shape"/> names, with one implementation, <c>Impl</c>: one
    /// <c>float</c>, or three <c>float4</c>s when <paramref name="wide"/>.
    /// <paramref name="anyValueSize"/> is the interface's
    /// <c>[anyValueSize]</c>, or <see langword="null"/> for none. Pins which
    /// layouts reflection reports and which it refuses (#255).
    /// </summary>
    public static string ExistentialSurface(int? anyValueSize, bool wide, string shape)
    {
        string attribute = anyValueSize is int n ? $"[anyValueSize({n})]\n" : string.Empty;
        string impl = wide
            ? "struct Impl : ISurface { float4 a; float4 b; float4 c; float4 shade() { return a * b * c; } };\n"
            : "struct Impl : ISurface { float a; float4 shade() { return float4(a); } };\n";
        (string declarations, string body, bool position) = shape switch
        {
            "Block" => (
                "ParameterBlock<ISurface> gSurface;",
                "gSurface.shade()",
                false),
            "TrailingInt" => (
                "struct Params { float4 before; ISurface surface; int after; }; ConstantBuffer<Params> gParams;",
                "gParams.before * gParams.surface.shade() * float(gParams.after)",
                false),
            "LeadFloat" => (
                "struct Params { float before; ISurface surface; float after; }; ParameterBlock<Params> gParams;",
                "gParams.surface.shade() * gParams.before * gParams.after",
                false),
            "Array" => (
                "struct Params { ISurface surfaces[2]; float4 after; }; ParameterBlock<Params> gParams;",
                "gParams.surfaces[uint(p.x) & 1].shade() * gParams.after",
                true),
            "Structured" => (
                "StructuredBuffer<ISurface> gSurfaces;",
                "gSurfaces[uint(p.x)].shade()",
                true),
            "StructuredFloat2" => (
                "struct Params { ISurface s; float2 b; }; StructuredBuffer<Params> gItems;",
                "gItems[uint(p.x)].s.shade() * gItems[uint(p.x)].b.x",
                true),
            "StructuredInt" => (
                "struct Params { ISurface surface; int after; }; StructuredBuffer<Params> gItems;",
                "gItems[uint(p.x)].surface.shade() * float(gItems[uint(p.x)].after)",
                true),
            "StructuredLead" => (
                "struct Params { float2 x; ISurface s; float after; }; StructuredBuffer<Params> gItems;",
                "gItems[uint(p.x)].s.shade() * gItems[uint(p.x)].x.x * gItems[uint(p.x)].after",
                true),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Not a fixture shape."),
        };

        return attribute
            + "interface ISurface { float4 shade(); };\n"
            + impl
            + declarations + "\n"
            + "[shader(\"fragment\")] float4 fragmentMain(" + (position ? "float4 p : SV_Position" : string.Empty)
            + ") : SV_Target { return " + body + "; }\n";
    }

    /// <summary>
    /// A generic struct specialized over an interface. Pins that reflection
    /// treats it like a plain struct (#255).
    /// </summary>
    public const string ExistentialGenericWrapper = """
        [anyValueSize(48)]
        interface ISurface { float4 shade(); };
        struct Impl : ISurface { float4 a; float4 shade() { return a; } };
        struct Wrap<T> { T value; int after; };
        ConstantBuffer<Wrap<ISurface>> gParams;
        [shader("fragment")] float4 fragmentMain() : SV_Target { return gParams.value.shade() * float(gParams.after); }
        """;

    /// <summary>
    /// <c>[anyValueSize]</c> on a base interface only. Pins that it does not
    /// size a value typed by the derived one (#255).
    /// </summary>
    public const string ExistentialInheritedSize = """
        [anyValueSize(48)] interface IBase { float4 base_(); };
        interface ISurface : IBase { float4 shade(); };
        struct Impl : ISurface
        {
            float4 a; float4 b; float4 c;
            float4 base_() { return a; }
            float4 shade() { return a * b * c; }
        };
        ParameterBlock<ISurface> gSurface;
        [shader("fragment")] float4 fragmentMain() : SV_Target { return gSurface.shade(); }
        """;

    /// <summary>
    /// Two interface values in one buffer, only the first of them sized. Pins
    /// that each interface needs its own <c>[anyValueSize]</c> (#255).
    /// </summary>
    public const string ExistentialTwoInterfaces = """
        [anyValueSize(48)]
        interface ISurface { float4 shade(); };
        interface IOther { float4 other(); };
        struct Impl : ISurface { float4 a; float4 shade() { return a; } };
        struct Oth : IOther { float4 a; float4 b; float4 c; float4 other() { return a * b * c; } };
        struct Params { ISurface surface; IOther second; int after; };
        ConstantBuffer<Params> gParams;
        [shader("fragment")] float4 fragmentMain() : SV_Target { return gParams.surface.shade() * gParams.second.other() * float(gParams.after); }
        """;

    // ---- Generation, the copy check and disagreeing stages (issue #255) ----

    private const string InterfaceItem = """
        [anyValueSize(16)] interface IShade { float4 shade(); }
        struct Plain : IShade { float value; float4 shade() { return float4(value); } }
        struct Item { IShade shading; float4 tint; }
        """;

    private const string InterfaceItemComputeEntry = """
        RWStructuredBuffer<float4> gOutput;
        [shader("compute")] [numthreads(1, 1, 1)]
        void computeMain(uint3 id : SV_DispatchThreadID)
        """;

    /// <summary>
    /// Reads an interface-typed field from an <c>RWStructuredBuffer</c> element.
    /// Pins the invalid <c>OpCopyLogical</c> this package refuses (#255).
    /// </summary>
    public const string ReadWriteInterfaceFieldRead =
        InterfaceItem + "\nRWStructuredBuffer<Item> gItems;\n" + InterfaceItemComputeEntry
        + " { gOutput[id.x] = gItems[id.x].shading.shade(); }\n";

    /// <summary>
    /// <see cref="ReadWriteInterfaceFieldRead"/> through a
    /// <c>RasterizerOrderedStructuredBuffer</c>, in a fragment shader (#255).
    /// </summary>
    public const string RasterizerOrderedInterfaceFieldRead =
        InterfaceItem + "\n" + """
        RasterizerOrderedStructuredBuffer<Item> gItems;
        [shader("fragment")] float4 fragmentMain(float4 p : SV_Position) : SV_Target { return gItems[uint(p.x)].shading.shade(); }
        """;

    /// <summary>
    /// The same field read from a read-only <c>StructuredBuffer</c>, which emits
    /// a valid module (#255).
    /// </summary>
    public const string ReadOnlyInterfaceFieldRead =
        InterfaceItem + "\nStructuredBuffer<Item> gItems;\n" + InterfaceItemComputeEntry
        + " { gOutput[id.x] = gItems[id.x].shading.shade(); }\n";

    /// <summary>
    /// An <c>RWStructuredBuffer</c> whose interface field is never read (#255).
    /// </summary>
    public const string ReadWriteOtherMemberRead =
        InterfaceItem + "\nRWStructuredBuffer<Item> gItems;\n" + InterfaceItemComputeEntry
        + " { gOutput[id.x] = gItems[id.x].tint; }\n";

    /// <summary>
    /// An <c>RWStructuredBuffer</c> of the interface type itself, which emits a
    /// valid module (#255).
    /// </summary>
    public const string ReadWriteInterfaceElementRead =
        InterfaceItem + "\nRWStructuredBuffer<IShade> gItems;\n" + InterfaceItemComputeEntry
        + " { gOutput[id.x] = gItems[id.x].shade(); }\n";

    /// <summary>
    /// Four entry points over one unsized interface-typed block, one of which
    /// also assigns a larger, unconformed type to the interface. Pins that Slang
    /// sizes the block per code generation, and that the package refuses the
    /// entry points that then disagree (#255, design spec E11 / E19).
    /// </summary>
    public const string DisagreeingStages = """
        interface ISurface { float4 shade(); };
        struct Small : ISurface { float a; float4 shade() { return float4(a); } };
        struct Huge : ISurface { float4x4 m; float4x4 n; float4 shade() { return mul(m, n[0]); } };
        struct Params { ISurface surface; float4 after; };
        ParameterBlock<Params> gParams;
        [shader("fragment")] float4 plainFs() : SV_Target { return gParams.surface.shade() * gParams.after; }
        [shader("fragment")] float4 constructsFs(float4 p : SV_Position) : SV_Target
        {
            ISurface s = gParams.surface;
            if (p.x > 0.5) { Huge h; h.m = float4x4(p, p, p, p); h.n = h.m; s = h; }
            return s.shade() * gParams.after;
        }
        [shader("vertex")] float4 untouchedVs(float3 p : POSITION) : SV_Position { return float4(p, 1.0); }
        [shader("fragment")] float4 onlyAfterFs() : SV_Target { return gParams.after; }
        """;

    /// <summary>
    /// <see cref="DisagreeingStages"/> with a block of descriptor handles
    /// declared first and sampled by <c>onlyAfterFs</c>. Pins that the bindless
    /// heap is reported while <c>Spirv</c> refuses entry points (#255).
    /// </summary>
    public static string DisagreeingStagesWithHandles { get; } =
        "struct Handles { Texture2D.Handle t; SamplerState.Handle s; }; ParameterBlock<Handles> gH;\n"
        + DisagreeingStages.Replace(
            "float4 onlyAfterFs() : SV_Target { return gParams.after; }",
            "float4 onlyAfterFs() : SV_Target { return gParams.after + gH.t.Sample(gH.s, float2(0.5)); }",
            StringComparison.Ordinal);

    /// <summary>
    /// A vertex entry point that generates and a fragment entry point that
    /// cannot. Pins that one failure leaves the others usable (#255).
    /// </summary>
    public const string OneEntryPointCannotGenerate = """
        interface ISurface { float4 shade(); };
        struct Glossy : ISurface { Texture2D t; float4 shade() { return t.Load(int3(0)); } };
        ParameterBlock<ISurface> gSurface;
        [shader("vertex")] float4 vertexMain(float3 p : POSITION) : SV_Position { return float4(p, 1.0); }
        [shader("fragment")] float4 fragmentMain() : SV_Target { return gSurface.shade(); }
        """;

    // ---- Interface values whose emitted size depends on the entry point
    // (issue #255, design spec E11, E16 and E23) ----

    /// <summary>
    /// An interface with no <c>[anyValueSize]</c>, a small implementation and a
    /// large one. Slang sizes a value of it per code generation, from the types
    /// that reach it, so an entry point that constructs a <c>Huge</c> lays a
    /// block out differently from one that only conforms <c>Small</c>. Pins both
    /// the stage comparison and the nested-struct copy refusal (#255). It starts
    /// with the interface, so that an attribute put in front of a source built
    /// from it lands there.
    /// </summary>
    public const string SizedByUseInterface =
        "interface ISurface { float4 shade(); };\n"
        + "struct Small : ISurface { float a; float4 shade() { return float4(a); } };\n"
        + "struct Huge : ISurface { float4x4 m; float4x4 n; float4 shade() { return mul(m, n[0]); } };\n";

    /// <summary>A block element holding a value of that interface (#255).</summary>
    public const string SizedByUseParams = "struct Params { ISurface surface; float4 after; };\n";

    /// <summary>
    /// Reads an interface value into a local and reassigns it. Pins which
    /// placements of the value give an invalid copy: a struct nested inside a
    /// constant buffer or parameter block does, a field of the block's element or
    /// of a structured buffer's nested struct does not (#255).
    /// </summary>
    public static string ReassignedInterfaceRead(string types, string declaration, string surface)
        => SizedByUseInterface + SizedByUseParams + types + "\n" + declaration + "\n"
            + "[shader(\"fragment\")] float4 fragmentMain(float4 p : SV_Position) : SV_Target\n"
            + "{ ISurface s = " + surface + "; if (p.x > 0.5) { Huge h; h.m = float4x4(p, p, p, p); h.n = h.m; s = h; } return s.shade(); }\n";

    // ---- Entry-point uniform parameters (issue #255, design spec E18) ----

    // Each is completed by the entry point's further parameters, ")", and its
    // semantic and body.
    private const string FragmentHead = "[shader(\"fragment\")] float4 fragmentMain(float2 uv : TEXCOORD0";

    private const string VertexHead = "[shader(\"vertex\")] float4 vertexMain(float3 p : POSITION";

    /// <summary>An entry-point texture beside globals and a block (#255).</summary>
    public const string EntryTextureBesideGlobals =
        "Texture2D gTex; SamplerState gSamp; struct B { float4 v; Texture2D t; }; ParameterBlock<B> gB;\n"
        + FragmentHead
        + ", uniform Texture2D tex) : SV_Target { return gTex.Sample(gSamp, uv) + tex.Sample(gSamp, uv) + gB.t.Sample(gSamp, uv) * gB.v; }";

    /// <summary>
    /// An entry-point <c>ParameterBlock</c>. Pins that Slang shifts the slots
    /// inside it by the entry scope's own offset (#255).
    /// </summary>
    public const string EntryParameterBlock =
        "Texture2D g0; Texture2D g1; Texture2D g2; SamplerState gSamp; struct M { float4 v; Texture2D t; Texture2D t2; };\n"
        + FragmentHead
        + ", uniform Texture2D a, uniform ParameterBlock<M> block) : SV_Target { return g0.Sample(gSamp, uv) + g1.Sample(gSamp, uv) + g2.Sample(gSamp, uv) + a.Sample(gSamp, uv) + block.t.Sample(gSamp, uv) + block.t2.Sample(gSamp, uv) * block.v; }";

    /// <summary>
    /// A block nested in an entry-point block: the slot shift applies at every
    /// depth (#255).
    /// </summary>
    public const string EntryNestedParameterBlock =
        "Texture2D g0; Texture2D g1; SamplerState gSamp; struct In { float4 v; Texture2D t; }; struct Out { float4 w; ParameterBlock<In> inner; Texture2D u; };\n"
        + FragmentHead
        + ", uniform Texture2D a, uniform ParameterBlock<Out> block) : SV_Target { return g0.Sample(gSamp, uv) + g1.Sample(gSamp, uv) + a.Sample(gSamp, uv) + block.u.Sample(gSamp, uv) * block.w + block.inner.t.Sample(gSamp, uv) * block.inner.v; }";

    /// <summary>
    /// An explicit set on an entry-point <c>ConstantBuffer&lt;T&gt;</c>, which
    /// needs the space correction of #180 as a global one does (#255).
    /// </summary>
    public const string EntryExplicitSetConstantBuffer =
        "struct Extra { float4 v; float t; }; Texture2D g0; Texture2D g1; SamplerState gSamp;\n"
        + FragmentHead
        + ", [[vk::binding(1, 3)]] uniform ConstantBuffer<Extra> cb, uniform Texture2D other) : SV_Target { return g0.Sample(gSamp, uv) + g1.Sample(gSamp, uv) + other.Sample(gSamp, uv) + cb.v * cb.t; }";

    /// <summary>
    /// A resource parameter on each of two entry points: each binding carries its
    /// own entry point's stage (#255).
    /// </summary>
    public const string EntryResourcesInTwoStages =
        "Texture2D g0; Texture2D g1;\n"
        + VertexHead
        + ", [[vk::binding(0, 1)]] uniform Texture2D a) : SV_Position { return a.Load(int3(0)) + g0.Load(int3(0)) + float4(p, 1.0); }\n"
        + FragmentHead
        + ", uniform Texture2D b) : SV_Target { return b.Load(int3(0)) + g1.Load(int3(0)); }";

    /// <summary>
    /// A compute entry point mixing resource parameters and ordinary data, which
    /// becomes its push-constant block (#255).
    /// </summary>
    public const string EntryComputeResourcesAndData =
        "Texture2D g0; Texture2D g1; SamplerState gSamp; RWStructuredBuffer<float4> gOut;\n"
        + "[shader(\"compute\")] [numthreads(1, 1, 1)] void computeMain(uint3 id : SV_DispatchThreadID, uniform StructuredBuffer<float4> a, uniform float k, uniform RWTexture2D<float4> t)\n"
        + "{ float4 v = a[id.x] * k + g0.SampleLevel(gSamp, float2(0), 0) + g1.SampleLevel(gSamp, float2(0), 0); gOut[id.x] = v; t[id.xy] = v; }";

    /// <summary>Ordinary data only: one push-constant block (#255).</summary>
    public const string EntryPushData =
        FragmentHead
        + ", uniform float a, uniform float4 b, uniform float2 c, uniform int d) : SV_Target { return b * a + float4(c, 0.0, 0.0) + float(d); }";

    /// <summary>Entry data on two entry points: two blocks at byte 0 (#255).</summary>
    public const string EntryPushDataInTwoStages =
        VertexHead
        + ", uniform float4 offset) : SV_Position { return float4(p, 1.0) + offset; }\n"
        + FragmentHead
        + ", uniform float2 scale, uniform float4 tint) : SV_Target { return tint * scale.x; }";

    /// <summary>The same parameter name on two entry points (#255).</summary>
    public const string EntryPushDataSameName =
        VertexHead
        + ", uniform float4 tint) : SV_Position { return float4(p, 1.0) + tint; }\n"
        + FragmentHead
        + ", uniform float4 tint) : SV_Target { return tint; }";

    /// <summary>
    /// A global push-constant block read by the vertex stage, beside fragment
    /// entry data (#255).
    /// </summary>
    public const string EntryPushDataBesideGlobalBlock =
        "struct Push { float4 g; }; [[vk::push_constant]] ConstantBuffer<Push> gPush;\n"
        + VertexHead
        + ") : SV_Position { return float4(p, 1.0) + gPush.g; }\n"
        + FragmentHead
        + ", uniform float4 tint) : SV_Target { return tint; }";

    /// <summary>
    /// A fragment entry point whose <c>uniform</c> data holds a value of an
    /// interface annotated <c>[anyValueSize]</c> (#255).
    /// </summary>
    public static string EntryInterfacePushData(int anyValueSize, string parameters, string expression)
        => $"[anyValueSize({anyValueSize})]\n"
            + "interface ISurface { float4 shade(); };\n"
            + "struct Impl : ISurface { float a; float4 shade() { return float4(a); } };\n"
            + FragmentHead + ", " + parameters + ") : SV_Target { return " + expression + "; }";

    // ---- The bindless heap (issue #255, design spec E13) ----

    /// <summary>
    /// A compute shader over a <c>ParameterBlock</c> with the given members, used
    /// to put descriptor handles of chosen kinds in the heap (#255).
    /// </summary>
    public static string HeapCompute(string fields, string body)
        => "struct Extra { float4 v; }; struct Handles { " + fields + " }; ParameterBlock<Handles> gH; "
            + "RWStructuredBuffer<float4> gOut; "
            + "[shader(\"compute\")] [numthreads(1,1,1)] void computeMain(uint3 id : SV_DispatchThreadID) { " + body + " }";

    /// <summary>A texture and a sampler handle: heap bindings 2 and 0.</summary>
    public const string HeapTextureFields = "Texture2D.Handle tex; SamplerState.Handle samp;";

    /// <summary>Samples through <see cref="HeapTextureFields"/>.</summary>
    public const string HeapTextureBody = "gOut[0] += gH.tex.SampleLevel(gH.samp, float2(0.5), 0);";

    private const string HeapHandlePair = "struct Handles { Texture2D.Handle t; SamplerState.Handle s; }; ";

    /// <summary>
    /// Handles in a push-constant block, in a program with no descriptor set
    /// (#255).
    /// </summary>
    public const string HeapBesidePushConstantsOnly =
        "struct Push { Texture2D.Handle t; SamplerState.Handle s; }; [[vk::push_constant]] ConstantBuffer<Push> gPush;\n"
        + FragmentHead + ") : SV_Target { return gPush.t.Sample(gPush.s, uv); }";

    /// <summary>Handles beside a block and an explicit set 5 (#255).</summary>
    public const string HeapBesideExplicitSet =
        HeapHandlePair + "ParameterBlock<Handles> gH; [[vk::binding(2, 5)]] Texture2D gX;\n"
        + FragmentHead + ") : SV_Target { return gH.t.Sample(gH.s, uv) + gX.Load(int3(0)); }";

    /// <summary>Handles beside two further blocks, one of them unread (#255).</summary>
    public const string HeapBesideThreeBlocks =
        HeapHandlePair + "ParameterBlock<Handles> gH; struct M { float4 v; }; ParameterBlock<M> gA; ParameterBlock<M> gUnread;\n"
        + FragmentHead + ") : SV_Target { return gH.t.Sample(gH.s, uv) + gA.v; }";

    /// <summary>Two stages of which only the fragment one samples (#255).</summary>
    public const string HeapSampledInOneStage =
        HeapHandlePair + "ParameterBlock<Handles> gH;\n"
        + VertexHead + ") : SV_Position { return float4(p, 1.0); }\n"
        + FragmentHead + ") : SV_Target { return gH.t.Sample(gH.s, uv); }";

    /// <summary>
    /// Handles constructed from raw bits, with no handle type in any declared
    /// layout. The module still declares the heap (#255).
    /// </summary>
    public const string HeapHandleFromBits = """
        uniform uint2 gBits;
        uniform uint2 gSampBits;
        RWStructuredBuffer<float4> gOut;
        [shader("compute")] [numthreads(1,1,1)] void computeMain(uint3 id : SV_DispatchThreadID)
        {
            DescriptorHandle<Texture2D> t = DescriptorHandle<Texture2D>(gBits);
            DescriptorHandle<SamplerState> s = DescriptorHandle<SamplerState>(gSampBits);
            gOut[0] = t.SampleLevel(s, float2(0.5), 0);
        }
        """;

    /// <summary>
    /// A resource-carrying implementation that holds handles, behind a sized
    /// interface: the layout is reported and the heap holds what it samples
    /// (#255).
    /// </summary>
    public const string HandleSurfaceModule = """
        [anyValueSize(32)] interface ISurface { float4 shade(float3 normal, float2 uv); };
        struct Handled : ISurface
        {
            float4 tint;
            Texture2D.Handle albedo;
            SamplerState.Handle samp;
            float4 shade(float3 normal, float2 uv) { return tint * albedo.Sample(samp, uv) * float4(normal, 1.0); }
        };
        ParameterBlock<ISurface> gSurface;
        [shader("fragment")] float4 fragmentMain(float3 normal : NORMAL, float2 uv : TEXCOORD0) : SV_Target { return gSurface.shade(normal, uv); }
        """;

    /// <summary>
    /// Entry-point blocks, a texture and handles together: the heap takes a set
    /// none of them uses (#255).
    /// </summary>
    public const string HeapBesideEntryPointResources =
        "struct M { float4 v; Texture2D t; }; SamplerState gSamp;\n"
        + FragmentHead
        + ", uniform ParameterBlock<M> a, uniform ParameterBlock<M> b, uniform Texture2D plain, uniform Texture2D.Handle h, uniform SamplerState.Handle s) : SV_Target { return h.Sample(s, uv) + a.t.Load(int3(0)) + b.v + plain.Load(int3(0)); }";
}
