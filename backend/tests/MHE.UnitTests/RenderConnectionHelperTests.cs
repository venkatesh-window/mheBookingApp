using MHE.Infrastructure;

namespace MHE.UnitTests;

public sealed class RenderConnectionHelperTests
{
    [Fact]
    public void NormalizeConnectionString_ParsesRenderPostgresUri_AndPreservesKeyValueStrings()
    {
        const string renderUri = "postgresql://mhe_app:p%40ssword123@dpg-12345.oregon-postgres.render.com:5432/mhe_booking";
        var normalized = PostgresConnectionHelper.NormalizeConnectionString(renderUri);

        Assert.Contains("Host=dpg-12345.oregon-postgres.render.com", normalized);
        Assert.Contains("Port=5432", normalized);
        Assert.Contains("Database=mhe_booking", normalized);
        Assert.Contains("Username=mhe_app", normalized);
        Assert.Contains("Password=p@ssword123", normalized);
        Assert.Contains("SSL Mode=Require", normalized);

        const string adoNet = "Host=127.0.0.1;Port=5432;Database=mhe_test;Username=postgres";
        Assert.Equal(adoNet, PostgresConnectionHelper.NormalizeConnectionString(adoNet));
    }
}
