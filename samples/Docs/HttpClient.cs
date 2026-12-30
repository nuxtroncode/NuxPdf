/// <summary>
/// Stands in for .NET's class of this name in the samples, which are run by the tests: no sample goes online. What a sample sends goes to
/// <see cref="Server"/>. The code that the guide shows is the same, and in a program of your own it is .NET's class.
/// </summary>
public sealed class HttpClient() : System.Net.Http.HttpClient(new Handler())
{
    /// <summary>What answers.</summary>
    public static Func<HttpRequestMessage, Task<HttpResponseMessage>> Server { get; set; } = _ => throw new HttpRequestException("The samples do not go online.");

    private sealed class Handler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Server(request);
    }
}
