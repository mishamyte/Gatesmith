/// Set filter: TLV on models 15/16 and 2C 00, with the compatible rules, one send, and read-back checks.
module Gatesmith.Device.Tests.FilterWriteTests

open System
open System.Threading
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink

let private ct = CancellationToken.None

/// The 2B block for a switch set (B §2.1), Zero not inverted (models 15/16).
let encode (s: FilterSet) =
    let b = Array.zeroCreate<byte> 32
    b[0] <- 0xAAuy
    b[1] <- 0x55uy

    let set i (m: byte) on =
        if on then
            b[i] <- b[i] ||| m

    set 4 0x10uy s.Filter1
    set 8 0x02uy s.Otp1
    set 0x10 0x01uy s.Counter
    set 0x10 0x04uy s.CounterMake
    set 0x10 0x08uy s.CounterDelete
    set 0x10 0x10uy s.Zero
    set 0x10 0x20uy s.Otp2Plus
    set 0x10 0x40uy s.Filter2
    set 0x10 0x80uy s.Filter2Exception
    set 0x11 0x01uy s.SmKeyPlus
    set 0x11 0x04uy s.SmKey
    set 0x11 0x10uy s.Otp2
    set 0x11 0x20uy s.Mf3
    set 0x12 0x01uy s.ILogic
    set 0x12 0x02uy s.MPlus
    set 0x12 0x40uy s.LocalFilterEn
    set 0x12 0x80uy s.AllowAllLocalFilterWork
    b

let private tagField =
    Map.ofList
        [
            0x83uy, FilterField.Otp1
            0x88uy, FilterField.ILogic
            0x82uy, FilterField.Zero
            0x84uy, FilterField.Otp2
            0x89uy, FilterField.Mf3
            0x85uy, FilterField.Filter2
            0x86uy, FilterField.Filter2Exception
            0x87uy, FilterField.Otp2Plus
            0x90uy, FilterField.SmKey
            0x91uy, FilterField.SmKey
            0x92uy, FilterField.SmKeyPlus
            0x93uy, FilterField.Counter
            0x95uy, FilterField.CounterDelete
            0x94uy, FilterField.CounterMake
            0x8Auy, FilterField.MPlus
            0x8Buy, FilterField.LocalFilterEn
            0x8Cuy, FilterField.AllowAllLocalFilterWork
        ]

let private m15Version = replyFrame Command.Version 0x55uy (hex "01 00 01 0F")
let private m15 = (DeviceInfo.tryDecode (hex "01 00 01 0F")).Value

/// A Matrix3-NFC that stores TLV writes. Filter 1 is not sent: the reader is assumed to set it to !Filter2.
let private nfcReader (mode: byte) (start: FilterSet) (writeReply: byte[] list option) =
    let mutable state = start

    fun (request: byte[]) ->
        match request[3] with
        | Command.Version -> [ m15Version ]
        | Command.ReadParams ->
            [
                replyFrame Command.ReadParams 0x55uy [| mode; 0uy; 0uy; 0uy; 0uy; 5uy; 0uy; 0uy; 0uy |]
            ]
        | Command.ReadFilters -> [ replyFrame Command.ReadFilters 0x55uy (encode state) ]
        | Command.WriteFilters ->
            match writeReply with
            | Some r -> r
            | None ->
                let items = request[7 .. request.Length - 3]

                for i in 0..3 .. items.Length - 3 do
                    state <- state.With(tagField[items[i]], items[i + 2] = 1uy)

                state <- state.With(FilterField.Filter1, not state.Filter2)
                [ replyFrame Command.WriteFilters 0x55uy [||] ]
        | _ -> []

let private writesOf (link: FakeLink) = link.WrittenWith Command.WriteFilters

let private block (s: FilterSet) = FilterBlock(encode s)

[<Fact>]
let ``TLV write: the compatible frame, read back and verified`` () =
    task {
        let start = FilterSet.Default
        let s, link, _, _ = session (nfcReader 1uy start None)
        let edited = start.With(FilterField.Counter, true).With(FilterField.Otp1, false)
        let! r = Reader(s).WriteFiltersAsync(m15, block start, edited, ct)
        // Counter on (90 01 01), OTP 1 off (95 01 00), the rest as the default set.
        test
            <@
                writesOf link =
                    [
                        "02 07 3C 2C 02 EB 33 83 01 00 88 01 00 82 01 01 84 01 01 89 01 01 85 01 00 86 01 00 "
                        + "87 01 01 90 01 01 91 01 01 92 01 01 93 01 01 95 01 00 94 01 00 8A 01 00 8B 01 00 "
                        + "8C 01 00 E6 0A"
                    ]
            @>

        test
            <@ link.Written |> List.take 3 = [ "02 07 07 28 00 38 00"; "02 07 07 2A 00 3A 00"; "02 07 07 2B 00 3B 00" ] @>

        test <@ r.Verified && r.Mismatches = [||] @>
    }

[<Fact>]
let ``TLV write matches the original for Filter 1 + Filter 2 Exc (reference-traffic, harness m15-1.0.1-f1-f2exc-setfilter)``
    ()
    =
    task {
        let start =
            FilterSet.Default
            |> fun s -> FilterFields.all |> Array.fold (fun (a: FilterSet) f -> a.With(f, false)) s
            |> fun s -> s.With(FilterField.Filter1, true).With(FilterField.Filter2Exception, true)

        let s, link, _, _ = session (nfcReader 1uy start None)
        let! r = Reader(s).WriteFiltersAsync(m15, block start, start, ct)

        test
            <@
                writesOf link =
                    [
                        "02 07 3C 2C 02 EB 33 83 01 00 88 01 00 82 01 00 84 01 00 89 01 00 85 01 00 86 01 00 87 01 00 90 01 00 91 01 00 92 01 00 93 01 00 95 01 00 94 01 00 8A 01 00 8B 01 00 8C 01 00 DE 0A"
                    ]
            @>

        test <@ r.Verified && not r.Expected.Filter2Exception @>
    }

[<Fact>]
let ``Matrix-II filters are never written: the model does not support it`` () =
    task {
        let matrix2 = (DeviceInfo.tryDecode (hex "0F 00 00 01")).Value

        let s, link, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ hex "02 07 0B 28 55 0F 00 00 01 A1 00" ]
                        Command.ReadParams, [ hex "02 07 0C 2A 55 01 00 00 00 A6 3B 01" ]
                        Command.ReadFilters, [ replyFrame Command.ReadFilters 0x55uy (encode FilterSet.Default) ]
                    ]
            )

        let b = block FilterSet.Default

        let! _ =
            Assert.ThrowsAsync<InvalidOperationException>(fun () ->
                Reader(s).WriteFiltersAsync(matrix2, b, FilterSet.Default, ct) :> _)

        test <@ writesOf link = [] @>
    }

[<Fact>]
let ``a reader that left protected mode since it was read is ReaderChanged, and nothing is sent`` () =
    task {
        let s, link, _, _ = session (nfcReader 0uy FilterSet.Default None)
        let b = block FilterSet.Default

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () ->
                Reader(s).WriteFiltersAsync(m15, b, FilterSet.Default, ct) :> _)

        let code = e.Code

        test
            <@
                code = ErrorCode.ReaderChanged
                && e.Message.Contains "not read"
                && writesOf link = []
            @>
    }

[<Fact>]
let ``a changed filter block stops the write`` () =
    task {
        let s, link, _, _ = session (nfcReader 1uy FilterSet.Default None)
        let stale = block (FilterSet.Default.With(FilterField.MPlus, true))

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () ->
                Reader(s).WriteFiltersAsync(m15, stale, FilterSet.Default, ct) :> _)

        test <@ e.Code = ErrorCode.ReaderChanged && writesOf link = [] @>
    }

[<Fact>]
let ``no reply to the TLV: WriteUnconfirmed, sent once`` () =
    task {
        let s, link, _, _ = session (nfcReader 1uy FilterSet.Default (Some []))
        let b = block FilterSet.Default

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () ->
                Reader(s).WriteFiltersAsync(m15, b, FilterSet.Default, ct) :> _)

        test <@ e.Code = ErrorCode.WriteUnconfirmed && (writesOf link).Length = 1 @>
    }

[<Fact>]
let ``2C 00 on CP-Z-2 is framed by 2B reads, sent once`` () =
    task {
        let s, link, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ Cpz2.version ]
                        Command.ReadFilters, [ Cpz2.filters ]
                        Command.WriteFilters, [ replyFrame Command.WriteFilters 0x55uy [||] ]
                    ]
            )

        let cpz2 = Cpz2.info
        let! r = Reader(s).AutoSetFiltersAsync(cpz2, ct)

        test
            <@
                link.Written =
                    [
                        "02 07 07 28 00 38 00"
                        "02 07 07 2B 00 3B 00"
                        "02 07 07 2C 00 3C 00"
                        "02 07 07 2B 00 3B 00"
                    ]
            @>

        test <@ r.Accepted && not (isNull (box r.Before)) && not (isNull (box r.After)) @>
    }

[<Fact>]
let ``2C 00 is refused on a Z-2, which takes a parameters card instead, before anything is sent`` () =
    task {
        let s, link, _, _ = session (byCommand [ Command.Version, [ Z2.version ] ])

        let! _ =
            Assert.ThrowsAsync<InvalidOperationException>(fun () -> Reader(s).AutoSetFiltersAsync(Z2.info, ct) :> _)

        test <@ link.Written = [] @>
    }

[<Fact>]
let ``2C 00 is refused on a Matrix-II, before anything is sent`` () =
    task {
        let matrix2 = (DeviceInfo.tryDecode (hex "0F 00 00 01")).Value

        let s, link, _, _ =
            session (byCommand [ Command.Version, [ hex "02 07 0B 28 55 0F 00 00 01 A1 00" ] ])

        let! _ =
            Assert.ThrowsAsync<InvalidOperationException>(fun () -> Reader(s).AutoSetFiltersAsync(matrix2, ct) :> _)

        test <@ link.Written = [] @>
    }

/// Answers the n-th 2B with `nth` instead of the reader's block.
let private on2B (n: int) (nth: byte[] list) (inner: byte[] -> byte[] list) =
    let reads = ref 0

    fun (request: byte[]) ->
        if request[3] = Command.ReadFilters then
            reads.Value <- reads.Value + 1

            if reads.Value = n then nth else inner request
        else
            inner request

[<Fact>]
let ``a TLV read-back without the AA 55 header is not decoded, so the write is not verified`` () =
    task {
        let start = FilterSet.Default
        let zeros = replyFrame Command.ReadFilters 0x55uy (Array.zeroCreate 32)
        let s, _, _, _ = session (on2B 2 [ zeros ] (nfcReader 1uy start None))

        let edited =
            FilterFields.all |> Array.fold (fun (a: FilterSet) f -> a.With(f, false)) start

        let! r = Reader(s).WriteFiltersAsync(m15, block start, edited, ct)
        let after, problem = r.After, r.ReadBackProblem

        test
            <@
                r.Accepted
                && isNull after
                && not r.Verified
                && problem = "the block has no AA 55 header"
            @>
    }

[<Fact>]
let ``silence on the TLV read-back still reports the accepted write`` () =
    task {
        let start = FilterSet.Default
        let s, link, _, _ = session (on2B 2 [] (nfcReader 1uy start None))

        let! r =
            Reader(s).WriteFiltersAsync(m15, block start, start.With(FilterField.Counter, true), ct)

        let after, problem = r.After, r.ReadBackProblem
        test <@ r.Accepted && isNull after && not (isNull problem) && (writesOf link).Length = 1 @>
    }

let private cpz2 = Cpz2.info

let private cpz2Reader =
    byCommand
        [
            Command.Version, [ Cpz2.version ]
            Command.ReadFilters, [ Cpz2.filters ]
            Command.WriteFilters, [ replyFrame Command.WriteFilters 0x55uy [||] ]
        ]

[<Fact>]
let ``2C 00: silence on the read after it leaves After null and says why`` () =
    task {
        let s, link, _, _ = session (on2B 2 [] cpz2Reader)
        let! r = Reader(s).AutoSetFiltersAsync(cpz2, ct)
        let before, after, problem = r.Before, r.After, r.ReadBackProblem
        test <@ r.Accepted && not (isNull before) && isNull after && not (isNull problem) @>
        test <@ (writesOf link).Length = 1 @>
    }

[<Fact>]
let ``2C 00: a broken 2B reply before it stops the setup, and 2C 00 is not sent`` () =
    task {
        let broken = corrupt Cpz2.filters
        let s, link, _, _ = session (on2B 1 [ broken ] cpz2Reader)

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () -> Reader(s).AutoSetFiltersAsync(cpz2, ct) :> _)

        let code = e.Code
        test <@ code = ErrorCode.BadChecksum && writesOf link = [] @>
    }

[<Fact>]
let ``2C 00: silence on the 2B before it still runs the setup (a model may not answer 2B)`` () =
    task {
        let s, link, _, _ = session (on2B 1 [] cpz2Reader)
        let! r = Reader(s).AutoSetFiltersAsync(cpz2, ct)
        let before, after = r.Before, r.After
        test <@ r.Accepted && isNull before && not (isNull after) && (writesOf link).Length = 1 @>
    }