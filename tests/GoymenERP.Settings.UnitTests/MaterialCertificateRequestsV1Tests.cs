using GoymenERP.BuildingBlocks.Certificates;

namespace GoymenERP.Settings.UnitTests;

public sealed class MaterialCertificateRequestsV1Tests
{
    [Fact]
    public void The_codes_are_fixed_because_stored_lines_and_screens_use_them()
        => Assert.Equal(["NotSpecified", "NotRequired", "Type31", "Type32"], MaterialCertificateRequestsV1.All);

    [Fact]
    public void Every_code_fits_the_column_length_the_modules_use()
        => Assert.All(MaterialCertificateRequestsV1.All,
            code => Assert.InRange(code.Length, 1, MaterialCertificateRequestsV1.MaxLength));

    [Theory]
    [InlineData("NotSpecified", true)]
    [InlineData("NotRequired", true)]
    [InlineData("Type31", true)]
    [InlineData("Type32", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("3.1", false)]
    [InlineData("type31", false)]
    [InlineData(" Type31", false)]
    [InlineData("Type22", false)]
    public void Only_an_exact_code_is_known(string? code, bool known)
        => Assert.Equal(known, MaterialCertificateRequestsV1.IsKnown(code));
}
