namespace ClassSoftwareHub.Desktop.Services;

internal sealed class SampleService
{
    public int CountLines(string text, bool includeEmpty, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var reader = new StringReader(text);
        var count = 0;
        while (reader.ReadLine() is { } line)
        {
            cancellation.ThrowIfCancellationRequested();
            if (includeEmpty || !string.IsNullOrWhiteSpace(line)) count++;
        }
        return count;
    }
}
