using System.Collections.Concurrent;
using CancellationTokensWebApp.Extensions;
using CancellationTokensWebApp.Helpers;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o =>
{
    o.TimestampFormat = "HH:mm:ss.fff ";
    o.SingleLine = true;
    o.ColorBehavior = Microsoft.Extensions.Logging.Console.LoggerColorBehavior.Enabled;
});

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// Global middleware to log client disconnects and map them to 499 when appropriate
app.Use(async (ctx, next) =>
{
    var logger = app.Logger;

    using var _ = ctx.RequestAborted.Register(
        () => logger.LogStat("RequestAborted fired for {Path}", ctx.Request.Path));

    try
    {
        await next();
    }
    catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
    {
        logger.LogStat("OperationCanceledException due to client disconnect on {Path}", ctx.Request.Path);
        if (!ctx.Response.HasStarted)
            ctx.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
    }
});

// ---- DEMOS ----

// 1. Slow request that ignores cancellation.
app.MapGet("/slow", async () =>
{
    var sw = app.Logger.StartStat("/slow (no token)");
    await Task.Delay(5000); // intentionally ignores cancellation
    app.Logger.EndStat("/slow (no token)", sw);
    return Results.Ok("done");
});

// 2. Slow request that respects cancellation.
app.MapGet("/slow-cancel", async (CancellationToken token) =>
{
    var sw = app.Logger.StartStat("/slow-cancel");
    try
    {
        await Task.Delay(5000, token);
        app.Logger.EndStat("/slow-cancel (completed)", sw);
        return Results.Ok("done");
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested)
    {
        app.Logger.CancelStat("/slow-cancel", sw);
        return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
    }
    catch (Exception ex)
    {
        app.Logger.FailStat("/slow-cancel", sw, ex);
        throw;
    }
});

// 3. Manual response streaming with cancellation.
app.MapGet("/ticks", async (HttpContext ctx, CancellationToken token) =>
{
    DemoHelpers.SetNoCache(ctx.Response);
    ctx.Response.ContentType = "text/plain";

    var sw = app.Logger.StartStat("/ticks (inline stream)");

    try
    {
        // Flush headers immediately so the client starts reading right away
        await ctx.Response.StartAsync(token);

        var i = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            await Task.Delay(1000, token);

            await ctx.Response.WriteAsync($"tick {i++}\n", token);
            await ctx.Response.Body.FlushAsync(token);
        }
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested)
    {
        app.Logger.CancelStat("/ticks (client cancelled)", sw);
    }
    catch (Exception ex)
    {
        app.Logger.CancelStat($"/ticks (error: {ex.Message})", sw);
        throw; // let middleware handle unexpected errors
    }
});

// 4. Parallel tasks with cancellation.
app.MapGet("/parallel", async (CancellationToken token) =>
{
    var sw = app.Logger.StartStat("/parallel");
    var ids = Enumerable.Range(1, 50);
    var bag = new ConcurrentBag<int>();

    try
    {
        await Parallel.ForEachAsync(ids, token, async (i, ct) =>
        {
            await Task.Delay(2000, ct);
            bag.Add(i);
        });

        app.Logger.EndStat("/parallel (completed)", sw);
        return Results.Json(new { processed = bag.Count });
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested)
    {
        app.Logger.CancelStat("/parallel", sw);
        return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
    }
});

// 5. Response composition with cancellation.
app.MapGet("/compose", async (CancellationToken requestAborted) =>
{
    var sw = app.Logger.StartStat("/compose");

    try
    {
        // Two independent pieces of work that honour cancellation.
        var a = DemoHelpers.DelayReturn("A", 500, requestAborted);
        var b = DemoHelpers.DelayReturn("B", 2000, requestAborted);

        var result = await Task.WhenAll(a, b);

        app.Logger.EndStat("/compose (completed)", sw);
        return Results.Json(result);
    }
    catch (OperationCanceledException) when (requestAborted.IsCancellationRequested)
    {
        app.Logger.CancelStat("/compose (client cancelled)", sw);
        return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
    }
});

// 6. File upload (throttled) with cancellation; use file ≤ 1MB.
app.MapPost("/upload", async (HttpRequest req, CancellationToken token) =>
{
    var sw = app.Logger.StartStat("/upload (throttled)");

    // Throttle settings for demo
    const int bytesPerSecond = 64 * 1024; // ~64 KB/s
    const int minChunkSize = 8 * 1024;  // ≥8 KB chunks

    try
    {
        // Write to a unique temp file so repeated demos don't collide
        var tmpPath = Path.Combine(Path.GetTempPath(), $"upload-{Guid.NewGuid():N}.bin");
        await using var dest = File.Create(tmpPath);

        var copied = await DemoHelpers.ThrottledCopyAsync(req.Body, dest, bytesPerSecond, minChunkSize, token);

        app.Logger.EndStat("/upload (completed)", sw);
        return Results.Ok(new { size = copied, throttledTo = $"{bytesPerSecond} B/s", path = tmpPath });
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested)
    {
        app.Logger.CancelStat("/upload (client cancelled)", sw);
        return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
    }
});

app.Run();