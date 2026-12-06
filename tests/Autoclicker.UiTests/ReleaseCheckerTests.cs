using System.Net;
using System.Net.Http;
using System.Text;
using Autoclicker.Services;

internal static class ReleaseCheckerTests
{
    private static int failures;

    public static bool Run()
    {
        failures = 0;
        var current = new Version(1, 2, 0, 1);
        CheckResult("newer stable version is available", Release("v1.2.1", false, false), current,
            ReleaseCheckState.UpdateAvailable, new Version(1, 2, 1, 0));
        CheckResult("equal four-component version is current", Release("1.2.0.1", false, false), current,
            ReleaseCheckState.UpToDate, new Version(1, 2, 0, 1));
        CheckResult("equal three-component version normalizes revision to zero", Release("1.2.0", false, false),
            new Version(1, 2, 0, 0), ReleaseCheckState.UpToDate, new Version(1, 2, 0, 0));
        CheckResult("older version remains current", Release("1.2.0", false, false), current,
            ReleaseCheckState.UpToDate, new Version(1, 2, 0, 0));
        CheckResult("prerelease tag is rejected", Release("1.2.2-beta", false, false), current,
            ReleaseCheckState.Unavailable);
        CheckResult("prerelease flag is rejected", Release("1.2.2", false, true), current,
            ReleaseCheckState.Unavailable);
        CheckResult("draft flag is rejected", Release("1.2.2", true, false), current,
            ReleaseCheckState.Unavailable);
        CheckResult("malformed version is rejected", Release("1.2", false, false), current,
            ReleaseCheckState.Unavailable);
        CheckResult("path-like version is rejected", Release("1.2.2/other", false, false), current,
            ReleaseCheckState.Unavailable);
        CheckHttpStatus("rate limit is reported", HttpStatusCode.Forbidden,
            ReleaseCheckState.Unavailable, "rate limit");
        CheckHttpStatus("unavailable response is reported", HttpStatusCode.ServiceUnavailable,
            ReleaseCheckState.Unavailable, "Could not check");
        CheckHttpStatus("redirect response is not followed", HttpStatusCode.Redirect,
            ReleaseCheckState.Unavailable, "Could not check");
        CheckOversizedResponse();
        CheckCancellation();
        Console.WriteLine($"Release checker: {(failures == 0 ? "all checks passed" : $"{failures} checks failed")}");
        return failures == 0;
    }

    private static HttpResponseMessage Release(string tag, bool draft, bool prerelease) => Json(
        $"{{\"tag_name\":\"{tag}\",\"draft\":{draft.ToString().ToLowerInvariant()},\"prerelease\":{prerelease.ToString().ToLowerInvariant()},\"html_url\":\"https://evil.example/ignored\"}}");

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private static void CheckResult(string name, HttpResponseMessage response, Version current,
        ReleaseCheckState expected, Version? expectedVersion = null)
    {
        var handler = new StubHandler((request, _) =>
        {
            Check(request.RequestUri?.AbsoluteUri == "https://api.github.com/repos/Chillnight/Autoclicker/releases/latest",
                "request uses the fixed GitHub API endpoint");
            return Task.FromResult(response);
        });
        using var client = new HttpClient(handler);
        using var checker = new GitHubReleaseChecker(client);
        var result = checker.CheckAsync(current, CancellationToken.None).GetAwaiter().GetResult();
        Check(result.State == expected && (expectedVersion is null || result.LatestVersion == expectedVersion), name);
        if (expected == ReleaseCheckState.UpdateAvailable)
            Check(result.ReleaseUrl?.AbsoluteUri == "https://github.com/Chillnight/Autoclicker/releases/tag/v1.2.1",
                "release URL is composed from the canonical repository and validated tag");
    }

    private static void CheckHttpStatus(string name, HttpStatusCode status, ReleaseCheckState expected, string message)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)));
        using var client = new HttpClient(handler);
        using var checker = new GitHubReleaseChecker(client);
        var result = checker.CheckAsync(new Version(1, 2, 0, 1), CancellationToken.None).GetAwaiter().GetResult();
        Check(result.State == expected && result.Message?.Contains(message, StringComparison.OrdinalIgnoreCase) == true, name);
    }

    private static void CheckOversizedResponse()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("{" + new string(' ', 70 * 1024) + "}")));
        using var client = new HttpClient(handler);
        using var checker = new GitHubReleaseChecker(client);
        var result = checker.CheckAsync(new Version(1, 2, 0, 1), CancellationToken.None).GetAwaiter().GetResult();
        Check(result.State == ReleaseCheckState.Unavailable && result.Message?.Contains("oversized") == true,
            "oversized response is bounded and rejected");
    }

    private static void CheckCancellation()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Json("{}");
        });
        using var client = new HttpClient(handler);
        using var checker = new GitHubReleaseChecker(client);
        using var cancellation = new CancellationTokenSource();
        var check = checker.CheckAsync(new Version(1, 2, 0, 1), cancellation.Token);
        entered.Task.GetAwaiter().GetResult();
        cancellation.Cancel();
        try
        {
            check.GetAwaiter().GetResult();
            Check(false, "caller cancellation propagates");
        }
        catch (OperationCanceledException) { Check(true, "caller cancellation propagates"); }
    }

    private static void Check(bool condition, string name)
    {
        Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name}");
        if (!condition) failures++;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
