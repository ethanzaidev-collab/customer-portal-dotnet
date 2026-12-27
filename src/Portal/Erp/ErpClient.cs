using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace CustomerPortal.Erp;

public sealed class ErpOptions
{
    public string BaseUrl { get; set; } = "http://localhost:8351";
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public double TimeoutSeconds { get; set; } = 5;
    public int PageSize { get; set; } = 50;

    /// <summary>Off in tests, which run the sync themselves.</summary>
    public bool SyncEnabled { get; set; } = true;
    public double SyncEverySeconds { get; set; } = 15;

    /// <summary>Order data older than this is announced as old.</summary>
    public double StaleAfterSeconds { get; set; } = 60;

    /// <summary>A full pass finds documents that were deleted in the ERP, which no change date shows.</summary>
    public double FullPassEveryMinutes { get; set; } = 60;
}

/// <summary>The ERP as a whole did not give a usable answer. What was copied so far stays valid.</summary>
public sealed class ErpUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <param name="ServerTime">The ERP's clock, from the Date header.</param>
public sealed record ErpPage(IReadOnlyList<JsonElement> Documents, DateTimeOffset? ServerTime);

/// <summary>Reads from the two OData V2 services. It only ever sends GET.</summary>
public sealed class ErpClient
{
    public const string SalesOrders = "sap/opu/odata/sap/API_SALES_ORDER_SRV/A_SalesOrder";
    public const string Deliveries = "sap/opu/odata/sap/API_OUTBOUND_DELIVERY_SRV;v=0002/A_OutbDeliveryHeader";
    private const string OrderParts = "to_Item,to_Item/to_ScheduleLine";
    private const string DeliveryParts = "to_DeliveryDocumentItem";

    private readonly HttpClient _http;
    private readonly ErpOptions _options;

    public ErpClient(HttpClient http, ErpOptions options)
    {
        _http = http;
        _options = options;
        http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
        http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        http.MaxResponseContentBufferSize = 20_000_000;
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.User}:{options.Password}")));
    }

    /// <summary>
    /// The next orders by number. Going by number and not by $skip means that an order that changes during the pass cannot push
    /// another one out of the next page.
    /// </summary>
    public Task<ErpPage> OrdersAsync(DateTimeOffset? changedSince, string? after, CancellationToken cancel) => ListAsync(SalesOrders, "SalesOrder",
        changedSince is { } since ? $"LastChangeDateTime ge datetimeoffset'{since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)}'" : null,
        after, OrderParts, cancel);

    public Task<ErpPage> DeliveriesAsync(DateOnly? changedSince, string? after, CancellationToken cancel) => ListAsync(Deliveries, "DeliveryDocument",
        changedSince is { } since ? $"LastChangeDate ge datetime'{since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}T00:00:00'" : null,
        after, DeliveryParts, cancel);

    /// <summary>One document, or null if the ERP does not have it.</summary>
    public Task<JsonElement?> OrderAsync(string number, CancellationToken cancel) => OneAsync(SalesOrders, number, OrderParts, cancel);

    public Task<JsonElement?> DeliveryAsync(string number, CancellationToken cancel) => OneAsync(Deliveries, number, DeliveryParts, cancel);

    private async Task<ErpPage> ListAsync(string set, string key, string? condition, string? after, string parts, CancellationToken cancel)
    {
        string filter = string.Join(" and ", new[] { condition, after is null ? null : $"{key} gt {Quote(after)}" }.OfType<string>());
        string query = $"$format=json&$orderby={key}&$top={_options.PageSize}&$expand={parts}"
            + (filter == "" ? "" : "&$filter=" + Uri.EscapeDataString(filter));
        var (body, time) = await GetAsync($"{set}?{query}", cancel);
        if (body is { } json && json.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            return new ErpPage(results.EnumerateArray().ToList(), time);
        }

        throw new ErpUnavailableException("The ERP answered with something that is not a list of documents");
    }

    private async Task<JsonElement?> OneAsync(string set, string number, string parts, CancellationToken cancel) =>
        (await GetAsync($"{set}({Uri.EscapeDataString(Quote(number))})?$format=json&$expand={parts}", cancel, missingIsFine: true)).Body;

    private static string Quote(string text) => $"'{text.Replace("'", "''")}'";

    private async Task<(JsonElement? Body, DateTimeOffset? Time)> GetAsync(string url, CancellationToken cancel, bool missingIsFine = false)
    {
        try
        {
            using var response = await _http.GetAsync(url, cancel);
            if (missingIsFine && response.StatusCode == HttpStatusCode.NotFound)
            {
                return (null, response.Headers.Date);
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new ErpUnavailableException($"The ERP answered with status {(int)response.StatusCode}");
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel));
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("d", out var d) && d.ValueKind == JsonValueKind.Object
                ? (d.Clone(), response.Headers.Date)
                : throw new ErpUnavailableException("The ERP answered with JSON that is not OData V2");
        }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new ErpUnavailableException($"The ERP did not answer within {_options.TimeoutSeconds:0.#} seconds", e);
        }
        catch (JsonException e)
        {
            throw new ErpUnavailableException("The ERP answered with something that is not JSON", e);
        }
        catch (HttpRequestException e)
        {
            throw new ErpUnavailableException("The connection to the ERP failed", e);
        }
    }
}
