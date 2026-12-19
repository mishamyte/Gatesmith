namespace Gatesmith.App.Tests;

using System.Buffers.Binary;
using System.Text;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// A flasher that sends nothing: it reports entering update mode, then each record (the first 1.55 s in, the rest
/// 0.55 s apart on its own clock), then Restart, at once. It ends Done, or at <see cref="FailAt"/> as
/// <see cref="Fails"/> or <see cref="Throws"/> say. With <see cref="PauseAt"/> set it waits after that record until
/// <see cref="Resume"/> or Stop; Stop is noticed only then. Past sending, Stop has no effect (as <see cref="IFlasher"/>
/// says). It refuses, as a test failure, an image the service should have refused.
/// </summary>
public sealed class FakeFlasher : IFlasher
{
    private readonly TaskCompletionSource resume = new();

    /// <summary>Gets or sets a value indicating whether the update ends Failed at <see cref="FailAt"/>.</summary>
    public bool Fails { get; set; }

    /// <summary>Gets or sets what it throws at <see cref="FailAt"/>, before reporting anything when 0.</summary>
    public Exception? Throws { get; set; }

    /// <summary>Gets or sets the record after which it fails; by default the middle one.</summary>
    public int? FailAt { get; set; }

    /// <summary>Gets or sets the record after which the update waits.</summary>
    public int? PauseAt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the update waits after reporting Restart, for Resume only.
    /// </summary>
    public bool PauseAtRestart { get; set; }

    /// <summary>Gets or sets what it throws once resumed after Restart: a bug in an update's last steps.</summary>
    public Exception? ThrowsAfterRestart { get; set; }

    /// <summary>Gets or sets a value indicating whether Stop throws, as a flasher passing the token on would.</summary>
    public bool StopThrows { get; set; }

    /// <summary>Gets or sets the reader whose identity a finished update changes, and to what.</summary>
    public (SimReader Reader, string Identity)? Becomes { get; set; }

    /// <summary>Gets the images the flasher was asked to send.</summary>
    public List<RomImage> Sent { get; } = [];

    /// <summary>Gets whether each update was told it resumes an unfinished one.</summary>
    public List<bool> Resuming { get; } = [];

    /// <summary>A firmware file: <paramref name="payload"/> bytes, banner, banner length, size (C §2).</summary>
    public static byte[] File(string banner, int payload)
    {
        var text = Encoding.ASCII.GetBytes(banner);
        var file = new byte[payload + text.Length + 8];
        for (var i = 0; i < payload; i++)
        {
            file[i] = (byte)i;
        }

        text.CopyTo(file, payload);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(file.Length - 8), (uint)text.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(file.Length - 4), (uint)file.Length);
        return file;
    }

    public void Resume() => resume.TrySetResult();

    public async Task<FlashResult> FlashAsync(
        Reader reader,
        DeviceInfo device,
        RomImage image,
        bool resuming,
        IProgress<FlashProgress> progress,
        CancellationToken stop)
    {
        if (Rom.Fit(device, image) is not (RomFit.Fits or RomFit.Unsure))
        {
            throw new InvalidOperationException("the service let through a file that is not for the reader");
        }

        // As a flasher does (IFlasher): the session is the update's, after an idle check's 28 that holds it. A Stop
        // asked before the call (the tests' Stopped) stands for one asked mid-update, noticed at PauseAt.
        using var session =
            await reader.Session.LockAsync(stop.IsCancellationRequested ? CancellationToken.None : stop);
        Sent.Add(image);
        Resuming.Add(resuming);
        var failAt = FailAt ?? image.Records / 2;
        if (Throws is { } early && failAt == 0)
        {
            throw early;
        }

        var elapsed = TimeSpan.FromSeconds(1);
        progress.Report(new FlashProgress(FlashStage.EnterUpdateMode, 0, image.Records, TimeSpan.Zero));
        for (var sent = 1; sent <= image.Records; sent++)
        {
            elapsed += TimeSpan.FromSeconds(0.55);
            progress.Report(new FlashProgress(FlashStage.Send, sent, image.Records, elapsed));
            if (sent == PauseAt && !await Paused(stop))
            {
                return FlashResult.Stopped;
            }

            if (sent == failAt && (Throws is not null || Fails))
            {
                return Throws is { } e ? throw e : FlashResult.Failed($"no reply to record {sent}");
            }
        }

        progress.Report(new FlashProgress(FlashStage.Restart, image.Records, image.Records, elapsed));
        if (PauseAtRestart)
        {
            await resume.Task;
        }

        if (ThrowsAfterRestart is { } bug)
        {
            throw bug;
        }

        if (Becomes is var (sim, identity))
        {
            sim.Identity = identity;
        }

        return FlashResult.Done;
    }

    /// <summary>Waits for <see cref="Resume"/>: true, or false when stopped first (unless Stop throws).</summary>
    private async Task<bool> Paused(CancellationToken stop)
    {
        try
        {
            await resume.Task.WaitAsync(stop);
            return true;
        }
        catch (OperationCanceledException) when (!StopThrows)
        {
            return false;
        }
    }
}
