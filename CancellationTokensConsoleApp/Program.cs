using var cts = new CancellationTokenSource();
var token = cts.Token;

var task = Task.Run(async () =>
{
    while (true)
    {
        token.ThrowIfCancellationRequested();
        await Task.Delay(500, token);
        Console.WriteLine("Doing something important...");
    }
}, token);

cts.CancelAfter(TimeSpan.FromSeconds(10));

try
{
    await task;
}
catch (OperationCanceledException)
{
    Console.WriteLine("Task was cancelled.");
}
