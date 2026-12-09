namespace Gatesmith.Device

open System

/// Why an exchange with the reader failed. The UI turns each code into advice.
type ErrorCode =
    /// Nothing came back: check the reader's 12 V supply, the wiring and the port.
    | NoReply = 1
    /// A reply started but stopped before its last byte.
    | Incomplete = 2
    /// A whole reply arrived with a wrong checksum.
    | BadChecksum = 3
    /// The reader answered, but not with status 55.
    | DeviceStatus = 4
    /// The converter disappeared (unplugged) or the port closed.
    | LinkLost = 5
    /// Another program holds the port.
    | PortBusy = 6
    /// The port could not be opened for another reason.
    | PortError = 7

/// The one exception type Gatesmith's device layer and transports throw.
type DeviceException =
    inherit Exception
    val Code: ErrorCode

    new(code: ErrorCode, message: string) =
        {
            inherit Exception(message)
            Code = code
        }

    new(code: ErrorCode, message: string, inner: exn) =
        {
            inherit Exception(message, inner)
            Code = code
        }