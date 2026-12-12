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
    /// The reader is not the one, or not in the state, an edit was based on: read it again.
    | ReaderChanged = 8
    /// A write got no reply: the reader may or may not have stored it. Read it again before anything else.
    | WriteUnconfirmed = 9
    /// The system did not let Gatesmith use the port: on Android, the user refused the USB permission request or let
    /// it go unanswered.
    | PortDenied = 10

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

/// A write the session did not send because its record or traffic log stopped: nothing went out. An
/// InvalidOperationException, so a caller that does not tell it apart still sees a refusal.
type WriteNotRecordedException(message: string, inner: exn) =
    inherit InvalidOperationException(message, inner)

/// File-system failures Gatesmith reports rather than crashes on: I/O errors and denied access.
[<AutoOpen>]
module DiskErrors =

    let (|DiskError|_|) (e: exn) =
        match e with
        | :? System.IO.IOException
        | :? System.UnauthorizedAccessException -> Some e
        | _ -> None

    /// Deletes a file if it can; a cleanup that fails must not hide the error that led to it.
    let internal tryDelete (path: string) =
        try
            System.IO.File.Delete path
        with DiskError _ ->
            ()

/// An error's text, made while a failure is reported: it never throws, as an exception's text may (its Message or
/// its ToString).
module ErrorText =

    /// Whether `e` is a bug: none of the failures Gatesmith reports (a DeviceException, a WriteNotRecordedException, a
    /// DiskError).
    [<CompiledName("IsBug")>]
    let isBug (e: exn) =
        match e with
        | :? DeviceException
        | :? WriteNotRecordedException
        | DiskError _ -> false
        | _ -> true

    /// What the user reads of `e`: a failure's message, or a bug's type and message; its type alone when that text
    /// cannot be made.
    [<CompiledName("Short")>]
    let short (e: exn) =
        try
            if isBug e then
                $"{e.GetType().Name}: {e.Message}"
            else
                e.Message
        with _ ->
            e.GetType().Name

    /// `e` whole (its stack trace too) after `what`, for a log; when that text cannot be made, its type and message,
    /// or its type alone.
    [<CompiledName("Whole")>]
    let whole (what: string) (e: exn) =
        try
            $"{what}: {e}"
        with _ ->
            try
                $"{what}: {e.GetType().FullName}: {e.Message}"
            with _ ->
                $"{what}: {e.GetType().FullName}"