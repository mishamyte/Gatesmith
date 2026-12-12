namespace Gatesmith.Device

open System

/// Why a port could not be opened or an exchange with the reader failed. The UI turns each code into advice.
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

/// What Gatesmith throws when a reader's port cannot be listed or opened, or an exchange with the reader fails:
/// ErrorCode says why.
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

    /// Whether `e`, out of an exchange no token can cancel, is a bug: anything but a DeviceException (a link turns
    /// what its port throws into LinkLost, ILink) or a WriteNotRecordedException. An IOException a link lets through
    /// is one.
    let internal isBug (e: exn) =
        not (e :? DeviceException || e :? WriteNotRecordedException)

    /// What the user reads of `e`: the message of a cancellation, a DiskError (an I/O error or denied access, a port's
    /// too) or a failure Gatesmith reports (not a bug), else its type and message; when its message cannot be read,
    /// its type and a remark that says so. A catch-all makes its text here; a catch of documented failures may use
    /// their Message.
    [<CompiledName("Short")>]
    let short (e: exn) =
        try
            match e with
            | :? OperationCanceledException
            | DiskError _ -> e.Message
            | _ when isBug e -> $"{e.GetType().Name}: {e.Message}"
            | _ -> e.Message
        with _ ->
            $"{e.GetType().Name}: (its message could not be read)"

    /// `e` whole after `what`, for a log: as its ToString, or, when that throws, piece by piece (each exception in
    /// the chain by type, message and stack trace), a piece that cannot be read said to be so.
    [<CompiledName("Whole")>]
    let whole (what: string) (e: exn) =
        let read (piece: unit -> string | null) =
            try
                string (piece ())
            with _ ->
                "(could not be read)"

        let rec pieces (e: exn) =
            let inner =
                match e.InnerException with
                | null -> ""
                | i -> $" ---> {pieces i}"

            let message = read (fun () -> e.Message)
            let trace = read (fun () -> e.StackTrace)
            $"{e.GetType().FullName}: {message}{inner}{Environment.NewLine}{trace}"

        try
            $"{what}: {e}"
        with _ ->
            $"{what}: {pieces e}"