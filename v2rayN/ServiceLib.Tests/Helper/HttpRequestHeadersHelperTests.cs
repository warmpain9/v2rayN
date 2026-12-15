namespace ServiceLib.Tests.Helper;

public class HttpRequestHeadersHelperTests
{
    [Test]
    public async Task GetDeviceHwidHeaders_ShouldReturnStableHexHwidAndDeviceInfo()
    {
        var first = HttpRequestHeadersHelper.GetDeviceHwidHeaders();
        var second = HttpRequestHeadersHelper.GetDeviceHwidHeaders();

        await first.ContainsKey("X-HWID").Should().BeTrue();
        await first["X-HWID"].Length.Should().BeEqualTo(32);
        await first["X-HWID"].Should().BeEqualTo(second["X-HWID"]);
        await first["X-Device-OS"].Should().NotBeEmpty();
        await first["X-Ver-OS"].Should().NotBeEmpty();
        await first["X-Device-Model"].Should().NotBeEmpty();
    }

    [Test]
    public async Task MergeWithHwidHeaders_ShouldAllowUserHeadersToOverride()
    {
        var userHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-HWID"] = "custom-hwid-123",
            ["X-Custom"] = "abc",
        };

        var merged = HttpRequestHeadersHelper.MergeWithHwidHeaders(userHeaders);

        await merged["X-HWID"].Should().BeEqualTo("custom-hwid-123");
        await merged["X-Custom"].Should().BeEqualTo("abc");
        await merged.ContainsKey("X-Device-OS").Should().BeTrue();
    }
}
