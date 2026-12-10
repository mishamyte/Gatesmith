namespace Gatesmith.App.Tests;

using System.Text;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// A flasher that sends nothing: it reports each stage and record at once, 0.55 s apart on its own clock, and ends as
/// set. With <see cref="PauseAt"/> set it waits after that record until <see cref="Resume"/>, or Stop.
/// </summary>
public sealed class FakeFlasher : IFlasher
{
    private readonly TaskCompletionSource resume = new();

    /// <summary>Gets or sets how the update ends when it is not stopped.</summary>
    public FlashEnd Ends { get; set; } = FlashEnd.Done;

    /// <summary>Gets or sets the record after which the update waits.</summary>
    public int? PauseAt { get; set; }

    /// <summary>Gets or sets the reader whose identity a finished update changes, and to what.</summary>
    public (SimReader Reader, string Identity)? Becomes { get; set; }

    /// <summary>Gets the images the flasher was asked to send.</summary>
    public List<RomImage> Sent { get; } = [];

    /// <summary>A firmware file: <paramref name="payload"/> bytes, banner, banner length, size (C §2).</summary>
    public static byte[] File(string banner, int payload)
    {
        var text = Encoding.ASCII.GetBytes(banner);
        return
        [
            .. Enumerable.Range(0, payload).Select(i => (byte)i),
            .. text,
            .. BitConverter.GetBytes((uint)text.Length),
            .. BitConverter.GetBytes((uint)(payload + text.Length + 8)),
        ];
    }

    public void Resume() => resume.TrySetResult();

    public async Task<FlashResult> FlashAsync(
        Reader reader, RomImage image, IProgress<FlashProgress> progress, CancellationToken stop)
    {
        Sent.Add(image);
        var elapsed = TimeSpan.FromSeconds(1);
        progress.Report(new FlashProgress(FlashStage.EnterUpdateMode, 0, image.Records, TimeSpan.Zero));
        for (var sent = 1; sent <= image.Records; sent++)
        {
            elapsed += TimeSpan.FromSeconds(0.55);
            progress.Report(new FlashProgress(FlashStage.Send, sent, image.Records, elapsed));
            if (sent == PauseAt)
            {
                try
                {
                    await resume.Task.WaitAsync(stop);
                }
                catch (OperationCanceledException)
                {
                    return new FlashResult(FlashEnd.Stopped, null);
                }
            }

            if (Ends == FlashEnd.Failed && sent == image.Records / 2)
            {
                return new FlashResult(FlashEnd.Failed, $"no reply to record {sent}");
            }
        }

        progress.Report(new FlashProgress(FlashStage.Restart, image.Records, image.Records, elapsed));
        if (Becomes is var (sim, identity))
        {
            sim.Identity = identity;
        }

        return new FlashResult(FlashEnd.Done, null);
    }
}
