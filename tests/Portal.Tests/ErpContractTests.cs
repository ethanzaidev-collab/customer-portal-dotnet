using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ErpStandIn;

namespace CustomerPortal.Tests;

/// <summary>
/// The portal has never talked to a real SAP system. What can be checked is that both sides keep to the published names: the
/// stand-in answers with the properties its $metadata declares, and the portal uses no others.
/// </summary>
public partial class ErpContractTests
{
    private static readonly XNamespace Edm = "http://schemas.microsoft.com/ado/2008/09/edm";

    private static async Task<HttpClient> Client(World world)
    {
        world.Open();
        await Task.CompletedTask;
        var client = new HttpClient
        {
            BaseAddress = new Uri(world.Portal.Services.GetService(typeof(Microsoft.Extensions.Options.IOptions<Erp.ErpOptions>)) is
            Microsoft.Extensions.Options.IOptions<Erp.ErpOptions> o ? o.Value.BaseUrl : "")
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("PORTAL_READER:local-demo-only")));
        return client;
    }

    [GeneratedRegex("""(?:Key|Text|Date|Time|Decimal|Children)\(\w+, "(\w+)"\)""")]
    private static partial Regex FieldRead();

    [Fact]
    public async Task Portal_and_stand_in_use_only_the_declared_names()
    {
        await using var world = await World.CreateAsync();
        using var client = await Client(world);
        var declared = new HashSet<string>();
        foreach (string service in new[] { ErpApp.SalesOrders, ErpApp.Deliveries })
        {
            var schema = XDocument.Parse(await client.GetStringAsync(service + "/$metadata"));
            foreach (var type in schema.Descendants(Edm + "EntityType"))
            {
                string set = type.Attribute("Name")!.Value.Replace("Type", "");
                var names = type.Elements().Where(e => e.Name == Edm + "Property" || e.Name == Edm + "NavigationProperty").Select(e => e.Attribute("Name")!.Value).ToHashSet();
                declared.UnionWith(names);
                var entity = Sample(world, set);
                Assert.Equal(names.Order(), entity.Properties.Keys.Concat(entity.Children.Keys).Order());
                foreach (var property in type.Elements(Edm + "Property"))
                {
                    string kind = property.Attribute("Type")!.Value;
                    var value = entity.Properties[property.Attribute("Name")!.Value];
                    Assert.True(value is null || kind == value switch { string => "Edm.String", decimal => "Edm.Decimal", DateOnly => "Edm.DateTime", _ => "Edm.DateTimeOffset" }, $"{set}.{property}");
                }
            }
        }

        string source = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "src/Portal/Erp/ErpDocuments.cs"));
        var read = FieldRead().Matches(source).Select(m => m.Groups[1].Value).Where(n => n != "results").ToHashSet();
        Assert.True(read.Count >= 30, $"only {read.Count} fields found in the source");
        Assert.Empty(read.Except(declared));
    }

    private static Entity Sample(World world, string set) => world.Erp.Read((orders, deliveries) =>
    {
        var order = ODataViews.Of(orders[0], world.Erp);
        var delivery = ODataViews.Of(deliveries[0]);
        return set switch
        {
            "A_SalesOrder" => order,
            "A_SalesOrderItem" => order.Children["to_Item"][0],
            "A_SalesOrderScheduleLine" => order.Children["to_Item"][0].Children["to_ScheduleLine"][0],
            "A_OutbDeliveryHeader" => delivery,
            _ => delivery.Children["to_DeliveryDocumentItem"][0],
        };
    });

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "CustomerPortal.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("Not inside the repository");
        }

        return folder.FullName;
    }

    [Fact]
    public async Task The_portal_only_reads()
    {
        await using var world = await World.CreateAsync();
        using var client = await Client(world);
        using var post = await client.PostAsync(ErpApp.SalesOrders + "/A_SalesOrder", null);
        Assert.Equal(System.Net.HttpStatusCode.MethodNotAllowed, post.StatusCode);
    }

    [Theory]
    [InlineData("$filter=substringof('1',SalesOrder)")]
    [InlineData("$filter=Unknown eq '1'")]
    [InlineData("$search=1")]
    [InlineData("$expand=to_Partner")]
    [InlineData("$filter=SalesOrder gt datetime'2026-01-01T00:00:00'")]
    public async Task The_stand_in_refuses_what_it_does_not_speak(string query)
    {
        await using var world = await World.CreateAsync(sync: false);
        using var client = await Client(world);
        using var answer = await client.GetAsync($"{ErpApp.SalesOrders}/A_SalesOrder?{query}");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, answer.StatusCode);
    }

    [Fact]
    public async Task Without_its_password_the_stand_in_says_nothing()
    {
        await using var world = await World.CreateAsync(sync: false, settings: new() { ["Erp:Password"] = "wrong" });
        Assert.False(await world.SyncAsync());
        Assert.Contains("status 401", (await (await world.SignInAsync(World.Ines)).GetAsync("/api/support/erp")).Text);
    }
}
