using System.Globalization;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests;

public sealed class PortTests
{
    /// <summary>Otherwise a test is red now and then, although nothing is wrong: "address already in use".</summary>
    [Fact]
    public void Nobody_else_can_get_a_port_that_a_test_has_chosen()
    {
        var ports = ParallelEnumerable.Range(0, 200).Select(_ => TestBankServer.FreePort()).ToList();

        Assert.Distinct(ports);
        const string givenByTheSystem = "/proc/sys/net/ipv4/ip_local_port_range"; // Linux, and so GitHub
        if (File.Exists(givenByTheSystem))
        {
            Assert.InRange(ports.Max(), 1024, int.Parse(File.ReadAllText(givenByTheSystem).Split('\t')[0], CultureInfo.InvariantCulture) - 1);
        }
    }
}
