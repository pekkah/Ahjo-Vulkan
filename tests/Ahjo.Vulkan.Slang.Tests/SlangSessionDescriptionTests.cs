using Ahjo.Vulkan.Slang.Native;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// <see cref="SlangSessionDescription"/> as a value: what an unset member reads
/// as, what its setters accept, and that an explicit default equals an unset
/// one (issue #280). No compiler is created here.
/// </summary>
public sealed class SlangSessionDescriptionTests
{
    [Fact]
    public void Unset_ReadsTheDefaults()
    {
        AssertDefaults(default);
        AssertDefaults(new());
        AssertDefaults(new() { Capabilities = [] });
    }

    [Theory]
    [InlineData(Slang.SlangOptimizationLevel.None)]
    [InlineData(Slang.SlangOptimizationLevel.Default)]
    [InlineData(Slang.SlangOptimizationLevel.High)]
    [InlineData(Slang.SlangOptimizationLevel.Maximal)]
    public void Optimization_RoundTrips(Slang.SlangOptimizationLevel level)
    {
        var description = new SlangSessionDescription { Optimization = level };

        Assert.Equal(level, description.Optimization);
    }

    [Theory]
    [InlineData(SlangLanguageStandard.Legacy)]
    [InlineData(SlangLanguageStandard.Slang2025)]
    [InlineData(SlangLanguageStandard.Slang2026)]
    public void LanguageVersion_RoundTrips(SlangLanguageStandard version)
    {
        var description = new SlangSessionDescription { LanguageVersion = version };

        Assert.Equal(version, description.LanguageVersion);
    }

    [Theory]
    [InlineData(
        SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_MODE_UNKNOWN,
        SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_ROW_MAJOR)]
    [InlineData(
        SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_ROW_MAJOR,
        SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_ROW_MAJOR)]
    [InlineData(
        SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_COLUMN_MAJOR,
        SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_COLUMN_MAJOR)]
    public void MatrixLayout_Reads(SlangMatrixLayoutMode set, SlangMatrixLayoutMode expected)
    {
        var description = new SlangSessionDescription { MatrixLayout = set };

        Assert.Equal(expected, description.MatrixLayout);
    }

    [Fact]
    public void ExplicitDefaults_EqualUnset()
    {
        SlangSessionDescription unset = default;

        var explicitDefaults = new SlangSessionDescription
        {
            Optimization = Slang.SlangOptimizationLevel.Default,
            LanguageVersion = SlangLanguageStandard.Slang2026,
            MatrixLayout = SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_ROW_MAJOR,
        };
        var unknownLayout = new SlangSessionDescription
        {
            MatrixLayout = SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_MODE_UNKNOWN,
        };

        Assert.Equal(unset, explicitDefaults);
        Assert.Equal(unset.GetHashCode(), explicitDefaults.GetHashCode());
        Assert.Equal(unset, unknownLayout);
        Assert.Equal(unset.GetHashCode(), unknownLayout.GetHashCode());

        Assert.NotEqual(unset, new SlangSessionDescription { Optimization = Slang.SlangOptimizationLevel.None });
        Assert.NotEqual(unset, new SlangSessionDescription { LanguageVersion = SlangLanguageStandard.Legacy });
        Assert.NotEqual(
            unset,
            new SlangSessionDescription { MatrixLayout = SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_COLUMN_MAJOR });
    }

    [Theory]
    [InlineData(4)]
    [InlineData(-1)]
    public void Optimization_Undeclared_Throws(int value)
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new SlangSessionDescription { Optimization = (Slang.SlangOptimizationLevel)value });

    [Theory]
    [InlineData(0)]
    [InlineData(2027)]
    public void LanguageVersion_Undeclared_Throws(int value)
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new SlangSessionDescription { LanguageVersion = (SlangLanguageStandard)value });

    [Theory]
    [InlineData(3)]
    public void MatrixLayout_Undeclared_Throws(int value)
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new SlangSessionDescription { MatrixLayout = (SlangMatrixLayoutMode)value });

    private static void AssertDefaults(SlangSessionDescription description)
    {
        Assert.Equal(Slang.SlangOptimizationLevel.Default, description.Optimization);
        Assert.Equal(SlangLanguageStandard.Slang2026, description.LanguageVersion);
        Assert.Equal(SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_ROW_MAJOR, description.MatrixLayout);
    }
}
