namespace Gatesmith.Device

open System
open System.Threading
open System.Threading.Tasks
open Gatesmith.Protocol

/// How the read of one block (2A parameters, 2B filters) went.
type BlockRead =
    /// Not asked: this model and mode skip it, and no probe asked for it (for 2B also: the parameters that give the
    /// mode were not read).
    | NotSent = 0
    /// Received in full. Parameters are decoded; a filter block still needs `HasValidHeader` to be decoded.
    | Read = 1
    /// The reader answered with a status other than 55.
    | Refused = 2
    /// The reader accepted the request but sent too little to decode.
    | TooShort = 3
    /// Sent, with no usable reply (none, or a broken frame). Only for a read beyond the original's (2B on the
    /// CP-Z-2 MF-I, or a probe), which must not fail the whole read.
    | Unanswered = 4

/// When a read asks for the filters (B §2): `ReadAllAsync` and `ReadResult`'s members share these.
module internal FilterReads =
    /// The 2A read shows protected mode (mode 1).
    let inProtectedMode (block: ParamBlock | null) =
        match block with
        | null -> false
        | b -> b.IsProtected

    /// 2B is part of the original's read: models 1/2/15/16 in protected mode (B §2).
    let byDefault (caps: Capabilities) block =
        caps.ReadsFilters && inProtectedMode block

/// Everything one Read param pass learned. Params and Filters are set exactly when their read is BlockRead.Read.
type ReadResult =
    {
        Device: DeviceInfo
        Capabilities: Capabilities
        ParamsRead: BlockRead
        /// Status of the 2A reply, for technical details; null when 2A was not sent (Z-2 desktop readers).
        ParamsStatus: Nullable<byte>
        Params: ParamBlock | null
        FiltersRead: BlockRead
        /// Status of the 2B reply, for technical details; null when 2B was not sent or not answered.
        FiltersStatus: Nullable<byte>
        Filters: FilterBlock | null
    }

    /// The 2A read shows protected mode (mode 1): the only mode in which a read asks for the filters, a probe aside.
    member r.InProtectedMode = FilterReads.inProtectedMode r.Params

    /// 2B is part of the original's read here (models 1/2/15/16 in protected mode, B §2), probe or not. False for the
    /// CP-Z-2 MF-I, whose read asks beyond the original's (`Capabilities.AlsoReadsFilters`), and for a probe elsewhere.
    member r.FiltersReadByDefault = FilterReads.byDefault r.Capabilities r.Params

    /// A CP-Z-2 MF-I refused 2B in its read, in protected mode: its firmware does not give its filters. 1.6.5 refuses
    /// them in master mode too, and refuses automatic setup there as well (SPEC §8 row 23, TESTPLAN L5/L6); 1.6.13
    /// and newer give them (row 24). A probe outside protected mode proves nothing.
    member r.FirmwareRefusesFilters =
        r.Capabilities.AlsoReadsFilters
        && r.InProtectedMode
        && r.FiltersRead = BlockRead.Refused

    /// The read asked for the filters as the original's does (`FiltersReadByDefault`) and was refused: the original
    /// then asks for master mode (B §1).
    member r.FiltersNeedMasterMode =
        r.FiltersReadByDefault && r.FiltersRead = BlockRead.Refused

/// One key-table slot. `Key` is empty when the reader refused; it stays in memory and is never logged.
type KeySlotResult =
    {
        Slot: int
        Status: byte
        Key: byte[]
        Kind: Nullable<KeyKind>
    }

    member r.Refused = r.Status <> Status.Ok || r.Key.Length = 0

/// How a write ended, as the session record and the archive show it. `Commands.ExitCode` maps it to 0, 1 or 3.
type WriteOutcome =
    /// Accepted, and the read-back shows every field as sent (parameters: and nothing else changed; filters: every
    /// switch but Filter 1).
    | Verified = 0
    /// Accepted, with nothing to compare the result with: automatic setup (read back), or every code of a
    /// parameters card (nothing to read back).
    | Applied = 1
    /// Accepted, but the read-back differs from what was sent, another field changed, or the read-back failed.
    | NotVerified = 2
    /// Refused, and the read-back proves nothing changed (automatic setup: also when 2B was not readable before).
    | Refused = 3
    /// Refused, yet the read-back shows the block changed.
    | RefusedButChanged = 4
    /// Refused, and no read-back shows whether anything changed.
    | RefusedUnchecked = 5
    /// Sent, but no reply confirmed it: the reader may or may not have stored it. No result has this outcome: the
    /// session record gives it to a write that ended in WriteUnconfirmed.
    | Unconfirmed = 6

module internal WriteOutcomes =

    /// The outcome every write result shares: accepted and verified, accepted only, or refused with what the
    /// read-back shows.
    let classify accepted verified nothingWritten readBack =
        if verified then WriteOutcome.Verified
        elif accepted then WriteOutcome.NotVerified
        elif nothingWritten then WriteOutcome.Refused
        elif not readBack then WriteOutcome.RefusedUnchecked
        else WriteOutcome.RefusedButChanged

/// What one Write param did. `After` is null when the read-back was refused or failed; `ReadBackProblem` says why.
type ParamWriteResult =
    {
        /// The 1C frame sent, exactly once.
        Frame: byte[]
        ReplyStatus: byte
        /// The reply's frame type byte: readers echo 0B (Matrix-II and CP-Z-2, hardware).
        ReplyFrameType: byte
        Before: ParamBlock
        Expected: ParamBlock
        After: ParamBlock | null
        /// Written fields the read-back does not show. Empty when the write was refused.
        Mismatches: ParamChange[]
        /// Fields outside the written bytes that changed anyway. Empty when the write was refused.
        ChangedElsewhere: ParamChange[]
        /// Why After is null, or null when it is not.
        ReadBackProblem: string | null
    }

    member r.Accepted = r.ReplyStatus = Status.Ok

    /// Accepted, read back, every written field as sent, and nothing else changed.
    member r.Verified =
        r.Accepted
        && not (isNull (box r.After))
        && Array.isEmpty r.Mismatches
        && Array.isEmpty r.ChangedElsewhere

    /// Refused, and the read-back shows the block as it was: the one outcome that proves nothing was written.
    member r.NothingWritten =
        not r.Accepted
        && (match r.After with
            | null -> false
            | a -> a = r.Before)

    member r.Outcome =
        WriteOutcomes.classify r.Accepted r.Verified r.NothingWritten (not (isNull r.After))

/// What one TLV filter write did. `After` is null when the read-back was refused, failed or had no AA 55 header;
/// `ReadBackProblem` says why.
type FilterWriteResult =
    {
        Frame: byte[]
        ReplyStatus: byte
        Before: FilterBlock
        /// The switches sent: the edit after the interlocks.
        Expected: FilterSet
        After: FilterBlock | null
        /// Switches the read-back does not show as sent (Filter 1 is not sent, so not checked).
        Mismatches: FilterChange[]
        /// Why After is null, or null when it is not.
        ReadBackProblem: string | null
    }

    member r.Accepted = r.ReplyStatus = Status.Ok

    member r.Verified =
        r.Accepted && not (isNull (box r.After)) && Array.isEmpty r.Mismatches

    /// Refused, and the read-back shows the block as it was: the one outcome that proves nothing was written.
    member r.NothingWritten =
        not r.Accepted
        && (match r.After with
            | null -> false
            | a -> a = r.Before)

    member r.Outcome =
        WriteOutcomes.classify r.Accepted r.Verified r.NothingWritten (not (isNull r.After))

/// What 2C 00 did. Before/After are 2B reads around it: null where the reader refused 2B, did not answer it or sent
/// too little, and After also when its read failed (ReadBackProblem says why).
type AutoSetResult =
    {
        Frame: byte[]
        ReplyStatus: byte
        Before: FilterBlock | null
        After: FilterBlock | null
        /// Why After is null, or null when it is not.
        ReadBackProblem: string | null
    }

    member r.Accepted = r.ReplyStatus = Status.Ok

    /// Refused, and 2B reads the same after as before. Also true when 2B could not be read before: there is
    /// nothing to compare, and the reader said no.
    member r.NothingWritten =
        not r.Accepted
        && (match r.Before with
            | null -> true
            | b ->
                match r.After with
                | null -> false
                | a -> a = b)

    /// Automatic setup has nothing to compare against: accepted and read back is Applied, not Verified.
    member r.Outcome =
        if r.Accepted && not (isNull r.After) then
            WriteOutcome.Applied
        else
            WriteOutcomes.classify r.Accepted false r.NothingWritten (not (isNull r.After))

/// What a parameters card's codes did on a Z-2 (B §5.5): sent in order, each once, up to the first the Z-2 did not
/// accept. Nothing can be read back: the switches show on the reader that later takes the card.
type ParametersCardResult =
    {
        /// The switches the codes were made from; a reader that takes the card holds FilterWrite.cardResult of them.
        Card: FilterSet
        /// How many codes the Z-2 accepted, from the first.
        Accepted: int
        /// The last reply's status: Ok when every code was accepted.
        ReplyStatus: byte
    }

    /// Every code of the card (FilterWrite.cardCodes), in send order; those after a refused one were not sent.
    member r.Codes = FilterWrite.cardCodes r.Card

    /// The 1F frames that went out: every one when armed, else up to and including the refused one.
    member r.Sent = FilterWrite.cardFrames r.Card |> Array.truncate (r.Accepted + 1)

    /// Every code accepted: the Z-2 writes the switches on the next key card made with its Object card, or old
    /// parameters card, shown to it.
    member r.Armed = r.Accepted >= r.Codes.Length

    /// The code the Z-2 refused, or null when it accepted every one.
    member r.RefusedCode = if r.Armed then Nullable() else Nullable r.Codes[r.Accepted]

    /// The Z-2 has no Object card registered (status 20; it forgets it when it loses power): show it the Object
    /// card, then make the card again.
    member r.NeedsObjectCard = r.ReplyStatus = Status.CardMustBeRegistered

    /// Applied when armed (nothing to compare with), Refused when the first code was refused, RefusedUnchecked when a
    /// later one was: whether the Z-2 waits for a card then is not known.
    member r.Outcome =
        if r.Armed then WriteOutcome.Applied
        elif r.Accepted = 0 then WriteOutcome.Refused
        else WriteOutcome.RefusedUnchecked

/// A parameters card that stopped with no answer, or after its first code went out (WriteUnconfirmed): its message
/// says how many codes the Z-2 accepted, and `Sent` lists the 1F frames that went out or may have, for the record.
type ParametersCardUnconfirmedException internal (message: string, sent: byte[][], inner: exn) =
    inherit DeviceException(ErrorCode.WriteUnconfirmed, message, inner)

    member _.Sent = sent

/// Operations built from the protocol core. Each holds the session lock for its whole run.
[<Sealed>]
type Reader(session: Session) =

    let changed what =
        DeviceException(ErrorCode.ReaderChanged, $"{what} changed since it was read: read the reader again")

    /// The 2A data as a block, or null when the reader refused or sent too little.
    let paramsOf (r: Reply) : ParamBlock | null =
        if r.IsOk && r.Data.Length >= 4 then
            ParamBlock r.Data
        else
            null

    /// The 2B data as a block, or null when the reader refused or sent too little.
    let filtersOf (r: Reply) : FilterBlock | null =
        if r.IsOk && r.Data.Length >= 32 then
            FilterBlock r.Data
        else
            null

    /// How a read went, given the block decoded from its reply.
    let readOf (r: Reply) (block: obj | null) =
        if not r.IsOk then BlockRead.Refused
        elif isNull block then BlockRead.TooShort
        else BlockRead.Read

    /// Why a read-back gave no block.
    let whyNot (read: Result<Reply, string>) : string | null =
        match read with
        | Ok r when r.IsOk -> "the reply was too short"
        | Ok _ -> "the reader refused the read"
        | Error m -> m

    /// Refuses (InvalidOperation) unless the Set filter decision for `device` is `path`.
    let requirePath (device: DeviceInfo) auto path (what: string) =
        let plan =
            FilterPlan.decide
                {
                    Device = device
                    Auto = auto
                    FiltersRead = false
                }

        if plan.Path <> path then
            invalidOp $"{what}: {plan.Reason}"

    /// 28 again: refuses when the model or firmware changed since `device` was read.
    let requireSameReader (device: DeviceInfo) (ct: CancellationToken) : Task =
        task {
            let! v = session.TransactAsync(Requests.version (), ct)

            if not v.IsOk || v.Data <> device.Raw then
                raise (changed "the reader's model or firmware")
        }

    /// A read after a write already happened: not cancellable (the user must learn what the reader holds), and any
    /// failure becomes Error with its short text (ErrorText.short), so it cannot hide the write's outcome. The log
    /// keeps the whole exception while it works.
    let readBack (request: byte[]) : Task<Result<Reply, string>> =
        task {
            try
                let! r = session.TransactAsync(request, CancellationToken.None)
                return Ok r
            with e ->
                session.NoteError("read-back after the write failed", e)
                return Error(ErrorText.short e)
        }

    member _.Session = session

    /// 28 → 2A (status checked) → 2B on models 1, 2, 15, 16 in protected mode (A §2.3, B §2), and on the CP-Z-2 MF-I
    /// in protected mode (SPEC §8 rows 6, 19), or always with `probeFilters`.
    member this.ReadAllAsync(probeFilters: bool, ct: CancellationToken) : Task<ReadResult> =
        this.ReadAllAsync(false, probeFilters, ct)

    /// As above; `probeParams` also sends 2A to models whose parameters are not read (Z-2 desktop readers).
    member _.ReadAllAsync(probeParams: bool, probeFilters: bool, ct: CancellationToken) : Task<ReadResult> =
        task {
            use! _lock = session.LockAsync ct
            let! v = session.TransactAsync(Requests.version (), ct)

            if not v.IsOk then
                raise (
                    DeviceException(
                        ErrorCode.DeviceStatus,
                        $"the reader refused the version request (status {v.Status:X2})"
                    )
                )

            let info =
                match DeviceInfo.tryDecode v.Data with
                | Some i -> i
                | None -> raise (DeviceException(ErrorCode.Incomplete, "the version reply is too short"))

            let caps = Capabilities.ofDevice info
            let mutable paramsRead = BlockRead.NotSent
            let mutable paramsStatus = Nullable()
            let mutable block: ParamBlock | null = null

            if caps.ReadsParams || probeParams then
                let! r = session.TransactAsync(Requests.readParams (), ct)
                paramsStatus <- Nullable r.Status
                block <- paramsOf r
                paramsRead <- readOf r block

            let filtersByDefault = FilterReads.byDefault caps block
            let filtersToo = caps.AlsoReadsFilters && FilterReads.inProtectedMode block

            let notRead (why: BlockRead) : Nullable<byte> * (FilterBlock | null) * BlockRead = Nullable(), null, why

            // 2B beyond the original's read (the CP-Z-2 MF-I's, a probe) is sent once, and a reader that does not
            // answer it, or answers garbled, is read without its filters. A lost link still ends the read.
            let beyond = not filtersByDefault

            let! filtersStatus, filters, filtersRead =
                if not (filtersByDefault || filtersToo || probeFilters) then
                    Task.FromResult(notRead BlockRead.NotSent)
                else
                    task {
                        try
                            let! r = session.TransactAsync(Requests.readFilters (), not beyond, ct)
                            let f = filtersOf r
                            return Nullable r.Status, f, readOf r f
                        with :? DeviceException as e when beyond && e.Code <> ErrorCode.LinkLost ->
                            session.Note $"no usable reply to 2B ({e.Code}): the filters are not read"
                            return notRead BlockRead.Unanswered
                    }

            return
                {
                    Device = info
                    Capabilities = caps
                    ParamsRead = paramsRead
                    ParamsStatus = paramsStatus
                    Params = block
                    FiltersRead = filtersRead
                    FiltersStatus = filtersStatus
                    Filters = filters
                }
        }

    /// 28 once, unlogged (Session.CheckAsync), under the session lock: for the app's check while idle. Returns the
    /// reply as it came, a refusal too, or throws DeviceException when the reader did not answer, answered garbled or
    /// the link was lost.
    member _.CheckAsync(ct: CancellationToken) : Task<Reply> =
        task {
            use! _lock = session.LockAsync ct
            return! session.CheckAsync(Requests.version (), ct)
        }

    /// 5E slots 0..31, stopping at the first refusal. Read-only.
    member _.ReadKeysAsync(ct: CancellationToken) : Task<KeySlotResult[]> =
        task {
            use! _lock = session.LockAsync ct
            let results = ResizeArray<KeySlotResult>()
            let mutable slot = 0
            let mutable go = true

            while go && slot < 32 do
                let! r = session.TransactAsync(Requests.readKeySlot slot, ct)

                if r.IsOk && r.Data.Length >= 6 then
                    let key = r.Data[0..5]

                    results.Add
                        {
                            Slot = slot
                            Status = r.Status
                            Key = key
                            Kind = Nullable(KeySlot.classify key)
                        }

                    slot <- slot + 1
                else
                    results.Add
                        {
                            Slot = slot
                            Status = r.Status
                            Key = [||]
                            Kind = Nullable()
                        }

                    go <- false

            return results.ToArray()
        }

    /// Write param (1C) under one lock: read 28 and 2A again and refuse if either differs from what the edit
    /// was based on; send `edited`'s frame under `policy` exactly once (never retried); read 2A back and
    /// compare it with what was written.
    member this.WriteParamsAsync
        (device: DeviceInfo, before: ParamBlock, edited: ParamBlock, policy: WritePolicy, ct: CancellationToken)
        : Task<ParamWriteResult> =
        task {
            if edited.Length <> before.Length then
                invalidArg (nameof edited) "the edited block must come from the same 2A reply"

            use! _lock = session.LockAsync ct
            do! requireSameReader device ct
            let caps = Capabilities.ofDevice device
            // Throws for Z-2 desktop readers and unknown models.
            let frame = edited.ToWriteFrame(caps, policy)

            let! p = session.TransactAsync(Requests.readParams (), ct)

            if not p.IsOk || p.Data <> before.Raw then
                raise (changed "the stored parameter block")

            session.Note $"Write param: {Hex.format frame}"

            let! w = session.TransactAsync(frame, ct)
            let! read = readBack (Requests.readParams ())

            let after =
                match read with
                | Ok r -> paramsOf r
                | Error _ -> null

            let mismatches, elsewhere =
                match after with
                | NonNull a when w.IsOk ->
                    ParamWrite.mismatches before frame a, ParamWrite.changedElsewhere before frame a
                | _ -> [||], [||]

            return
                {
                    Frame = frame
                    ReplyStatus = w.Status
                    ReplyFrameType = w.FrameType
                    Before = before
                    Expected = ParamWrite.expectedAfter before frame
                    After = after
                    Mismatches = mismatches
                    ChangedElsewhere = elsewhere
                    ReadBackProblem = if isNull after then whyNot read else null
                }
        }

    /// Set filter with the TLV frame (models 15/16, B §3): read 28, 2A, 2B again and
    /// refuse if the reader or its filter block changed; send the TLV for `edited` after the interlocks,
    /// once; read 2B back and compare the switches.
    member this.WriteFiltersAsync
        (device: DeviceInfo, before: FilterBlock, edited: FilterSet, ct: CancellationToken)
        : Task<FilterWriteResult> =
        task {
            use! _lock = session.LockAsync ct
            do! requireSameReader device ct
            let caps = Capabilities.ofDevice device
            let! p = session.TransactAsync(Requests.readParams (), ct)

            let protectedMode = FilterReads.inProtectedMode (paramsOf p)

            let! f = session.TransactAsync(Requests.readFilters (), ct)

            let readBlock =
                match filtersOf f with
                | NonNull b -> b.HasValidHeader
                | Null -> false

            let input =
                {
                    Device = device
                    Auto = false
                    FiltersRead = protectedMode && readBlock
                }

            let plan = FilterPlan.decide input

            // A model without the TLV write is the caller's mistake; a reader that left protected mode or lost
            // its block since the caller read it has changed.
            if
                (FilterPlan.decide { input with FiltersRead = true }).Path
                <> FilterWritePath.Tlv
            then
                invalidOp $"no TLV filter write on this model: {plan.Reason}"

            if plan.Path <> FilterWritePath.Tlv then
                raise (changed $"the reader's state ({plan.Reason})")

            if f.Data[0..31] <> before.Raw then
                raise (changed "the filter block")

            let expected = edited.WithInterlocks()
            let frame = FilterWrite.tlv expected
            session.Note $"Set filter: {Hex.format frame}"
            let! w = session.TransactAsync(frame, ct)
            let! read = readBack (Requests.readFilters ())

            let block =
                match read with
                | Ok r -> filtersOf r
                | Error _ -> null

            let headerless =
                match block with
                | NonNull b -> not b.HasValidHeader
                | Null -> false

            if headerless then
                session.Note "the 2B read-back has no AA 55 header: not decoded"

            let after = if headerless then null else block

            // Filter 1 is not in the TLV frame (the reader decides it), so it is not checked.
            let mismatches =
                match after with
                | NonNull a when w.IsOk ->
                    FilterPlan.changes expected (a.Decode caps.FilterLayout)
                    |> Array.filter (fun c -> c.Field <> FilterField.Filter1)
                | _ -> [||]

            return
                {
                    Frame = frame
                    ReplyStatus = w.Status
                    Before = before
                    Expected = expected
                    After = after
                    Mismatches = mismatches
                    ReadBackProblem =
                        if headerless then "the block has no AA 55 header"
                        elif isNull after then whyNot read
                        else null
                }
        }

    /// A parameters card (B §5.5): `card`'s 1F codes to a Z-2 desktop reader, after 28 shows it is still `device`.
    /// Each code goes once, in order, and the first reply that is not Ok stops them, as the original does. Once the
    /// first went out, cancelling no longer stops the rest. Any failure once a code went out (no reply, a lost link, a
    /// log that stopped before the next code) ends in WriteUnconfirmed, saying how many codes were accepted: the Z-2
    /// may or may not wait for a card, perhaps with only part of the list.
    member _.ArmParametersCardAsync
        (device: DeviceInfo, card: FilterSet, ct: CancellationToken)
        : Task<ParametersCardResult> =
        task {
            use! _lock = session.LockAsync ct
            requirePath device false FilterWritePath.ParametersCard "no parameters card here"

            if not (FilterPlan.isCard card) then
                invalidArg (nameof card) "a parameters card carries only the switches of FilterFields.onCard"

            do! requireSameReader device ct
            let frames = FilterWrite.cardFrames card
            session.Note $"parameters card: codes {Hex.format (FilterWrite.cardCodes card)}"
            let mutable accepted = 0
            let mutable status = Status.Ok

            // `out`: how many frames went out or may have: the one being sent too once it started out
            // (WriteUnconfirmed); not when it failed before going out.
            let partly (why: string) (inner: exn) (out: int) =
                ParametersCardUnconfirmedException(
                    $"{accepted} of {frames.Length} codes accepted, then {why}",
                    Array.truncate out frames,
                    inner
                )

            while status = Status.Ok && accepted < frames.Length do
                let token = if accepted = 0 then ct else CancellationToken.None

                let! r =
                    task {
                        try
                            return! session.TransactAsync(frames[accepted], token)
                        with
                        | :? DeviceException as e when e.Code = ErrorCode.WriteUnconfirmed ->
                            return raise (partly e.Message e (accepted + 1))
                        // Session makes whatever a started write throws WriteUnconfirmed: anything else came before
                        // this frame went out (a lost link, the record or its log stopped, a bug).
                        | e when accepted > 0 ->
                            if ErrorText.isBug e then
                                session.NoteBug e

                            return raise (partly $"nothing more was sent: {ErrorText.short e}" e accepted)
                    }

                status <- r.Status

                if r.IsOk then
                    accepted <- accepted + 1

            return
                {
                    Card = card
                    Accepted = accepted
                    ReplyStatus = status
                }
        }

    /// Automatic filter setup (2C 00, B §3): model 4's Set filter, or 13–16 when asked for. Reads 2B before and
    /// after (read-only, refused on some models) so the effect shows. On a CP-Z-2 1.7.20 in master mode it set the
    /// factory defaults from every clone filter off (B §2.1); on 1.7.28, already at the defaults, it set only bit
    /// 0x11.6 (SPEC §8 row 19). Other firmware and models are unmeasured.
    member this.AutoSetFiltersAsync(device: DeviceInfo, ct: CancellationToken) : Task<AutoSetResult> =
        task {
            use! _lock = session.LockAsync ct
            requirePath device true FilterWritePath.AutoSet "no 2C 00 here"
            do! requireSameReader device ct

            // Before: a refusal or silence (a model that may not implement 2B) leaves it null; a broken reply or a
            // lost link stops here, before anything is sent.
            let! before =
                task {
                    try
                        let! r = session.TransactAsync(Requests.readFilters (), ct)
                        return filtersOf r
                    with :? DeviceException as e when e.Code = ErrorCode.NoReply ->
                        session.Note $"2B before automatic setup: {e.Message}"
                        return null
                }

            let frame = Requests.filterAutoSet ()
            session.Note "automatic filter setup: 2C 00"
            let! w = session.TransactAsync(frame, ct)
            let! read = readBack (Requests.readFilters ())

            let after =
                match read with
                | Ok r -> filtersOf r
                | Error _ -> null

            return
                {
                    Frame = frame
                    ReplyStatus = w.Status
                    Before = before
                    After = after
                    ReadBackProblem = if isNull after then whyNot read else null
                }
        }