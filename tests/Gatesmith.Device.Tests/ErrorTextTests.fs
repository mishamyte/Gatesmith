module Gatesmith.Device.Tests.ErrorTextTests

open System
open System.IO
open Xunit
open Swensen.Unquote
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink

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
let ``the short text is a failure's message, else type and message, and says when the message cannot be read`` () =
    let cases: exn list =
        [
            DeviceException(ErrorCode.LinkLost, "COM11 is gone")
            WriteNotRecordedException("not sent", IOException "disk full")
            IOException "disk full"
            UnauthorizedAccessException "denied"
            OperationCanceledException "cancelled"
            InvalidOperationException "a bug"
            Untellable()
        ]

    let texts = cases |> List.map ErrorText.short
    // Every failure Gatesmith reports (not a bug) reads by its message.
    let reported =
        cases
        |> List.filter (ErrorText.isBug >> not)
        |> List.forall (fun e -> ErrorText.short e = e.Message)

    test <@ reported @>

    test
        <@
            texts =
                [
                    "COM11 is gone"
                    "not sent"
                    "disk full"
                    "denied"
                    "cancelled"
                    "InvalidOperationException: a bug"
                    "Untellable: (its message could not be read)"
                ]
        @>

[<Fact>]
let ``the whole text is ToString, or, when that throws, each exception of the chain by type and message`` () =
    let bug = InvalidOperationException "a bug"
    let whole = ErrorText.whole "w" bug
    // A LinkLost over a link's bug whose message cannot be read, as Session.lost wraps one: its own text reads, its
    // ToString not.
    let chain =
        ErrorText.whole "w" (DeviceException(ErrorCode.LinkLost, "fake: a bug", Untellable()))

    let nl = Environment.NewLine
    let deviceName = typeof<DeviceException>.FullName
    test <@ whole = $"w: {bug}" @>
    test <@ chain = $"w: {deviceName}: fake: a bug ---> {untellableWhole}{nl}{nl}" @>