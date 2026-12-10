namespace Gatesmith.Device

open System
open System.Threading
open System.Threading.Tasks

/// A byte pipe to one reader: a serial port, an Android USB connection, or a test script.
/// Implementations keep one reader thread per port feeding a queue, so ReadAsync can honour its timeout
/// on every platform (SerialStream ignores cancellation on Windows, dotnet/runtime #30850).
type ILink =
    inherit IAsyncDisposable

    abstract Name: string

    /// Sends the bytes. Throws DeviceException(LinkLost) when the device is gone, whatever the platform raised;
    /// OperationCanceledException only when `ct` was cancelled.
    abstract WriteAsync: data: ReadOnlyMemory<byte> * ct: CancellationToken -> Task

    /// Copies bytes that have arrived, waiting up to `timeout` for the first one.
    /// Returns 0 when nothing arrived in time. Throws DeviceException(LinkLost) when the device is gone.
    abstract ReadAsync: buffer: Memory<byte> * timeout: TimeSpan * ct: CancellationToken -> Task<int>