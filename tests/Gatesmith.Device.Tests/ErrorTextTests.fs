module Gatesmith.Device.Tests.ErrorTextTests

open System
open System.IO
open Xunit
open Swensen.Unquote
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink

/// An exception whose ToString throws, while its message reads.
type private Opaque() =
    inherit Exception("opaque")
    override _.ToString() = invalidOp "no text"

[<Fact>]
let ``out of an exchange, a bug is anything but a device's failure or a write left unsent`` () =
    let cases: exn list =
        [
            DeviceException(ErrorCode.LinkLost, "gone")
            WriteNotRecordedException("not sent", IOException "disk full")
            IOException "port gone"
            InvalidOperationException "a bug"
        ]

    let bugs = cases |> List.map ErrorText.isBug
    test <@ bugs = [ false; false; true; true ] @>

[<Fact>]
let ``the short text is a failure's message, a bug's type and message, or the type when the message cannot be read``
    ()
    =
    let cases: exn list =
        [
            DeviceException(ErrorCode.LinkLost, "COM11 is gone")
            WriteNotRecordedException("not sent", IOException "disk full")
            IOException "disk full"
            UnauthorizedAccessException "denied"
            InvalidOperationException "a bug"
            Untellable()
        ]

    let texts = cases |> List.map ErrorText.short

    test
        <@
            texts =
                [
                    "COM11 is gone"
                    "not sent"
                    "disk full"
                    "denied"
                    "InvalidOperationException: a bug"
                    "Untellable"
                ]
        @>

[<Fact>]
let ``the whole text is ToString, or, when that throws, each exception of the chain by type and message`` () =
    let bug = InvalidOperationException "a bug"
    let whole = ErrorText.whole "w" bug
    let opaque = ErrorText.whole "w" (Opaque())
    // What Session.lost makes of a link's bug whose message cannot be read: its own text reads, its ToString not.
    let chain =
        ErrorText.whole "w" (DeviceException(ErrorCode.LinkLost, "fake: Untellable", Untellable()))

    let nl = Environment.NewLine
    let opaqueName = typeof<Opaque>.FullName
    let deviceName = typeof<DeviceException>.FullName
    test <@ whole = $"w: {bug}" @>
    test <@ opaque = $"w: {opaqueName}: opaque{nl}" @>
    test <@ chain = $"w: {deviceName}: fake: Untellable ---> {untellableWhole}{nl}{nl}" @>