namespace Gatesmith.Device

open System
open System.Threading
open System.Threading.Tasks
open Gatesmith.Protocol

/// Everything one Read param pass learned. Params/Filters are null when not read or refused.
type ReadResult =
    {
        Device: DeviceInfo
        Capabilities: Capabilities
        /// Status of the 2A reply; null if 2A was not sent (Z-2 desktop readers).
        ParamsStatus: Nullable<byte>
        Params: ParamBlock | null
        /// 2B is part of the normal read here (models 1/2/15/16 in protected mode), not a probe.
        FiltersReadByDefault: bool
        /// Status of the 2B reply; null if 2B was not sent.
        FiltersStatus: Nullable<byte>
        Filters: FilterBlock | null
    }

/// One key-table slot. `Key` is empty when the reader refused; it stays in memory and is never logged.
type KeySlotResult =
    {
        Slot: int
        Status: byte
        Key: byte[]
        Kind: Nullable<KeyKind>
    }

    member r.Refused = r.Status <> Status.Ok || r.Key.Length = 0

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
        Mismatches: ParamChange list
        /// Fields outside the written bytes that changed anyway. Empty when the write was refused.
        ChangedElsewhere: ParamChange list
        /// Why After is null, or null when it is not.
        ReadBackProblem: string | null
    }

    member r.Accepted = r.ReplyStatus = Status.Ok

    /// Accepted, read back, every written field as sent, and nothing else changed.
    member r.Verified =
        r.Accepted
        && not (isNull (box r.After))
        && List.isEmpty r.Mismatches
        && List.isEmpty r.ChangedElsewhere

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
        /// Switches the read-back does not show as sent.
        Mismatches: ParamChange list
        /// Why After is null, or null when it is not.
        ReadBackProblem: string | null
    }

    member r.Accepted = r.ReplyStatus = Status.Ok

    member r.Verified =
        r.Accepted && not (isNull (box r.After)) && List.isEmpty r.Mismatches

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

/// Operations built from the protocol core. Each holds the session lock for its whole run.
[<Sealed>]
type Reader(session: Session) =

    member _.Session = session

    /// 28 → 2A (status checked) → 2B on models 1, 2, 15, 16 in protected mode (A §2.3, B §2), or always with
    /// `probeFilters`.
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
            let mutable paramsStatus = Nullable()
            let mutable block: ParamBlock | null = null

            if caps.ReadsParams || probeParams then
                let! r = session.TransactAsync(Requests.readParams (), ct)
                paramsStatus <- Nullable r.Status

                if r.IsOk && r.Data.Length >= 4 then
                    block <- ParamBlock r.Data

            let filtersByDefault =
                match block with
                | null -> false
                | b -> caps.ReadsFilters && b.Mode = 1

            let mutable filtersStatus = Nullable()
            let mutable filters: FilterBlock | null = null

            if filtersByDefault || probeFilters then
                let! r = session.TransactAsync(Requests.readFilters (), ct)
                filtersStatus <- Nullable r.Status

                if r.IsOk && r.Data.Length >= 32 then
                    filters <- FilterBlock r.Data

            return
                {
                    Device = info
                    Capabilities = caps
                    ParamsStatus = paramsStatus
                    Params = block
                    FiltersReadByDefault = filtersByDefault
                    FiltersStatus = filtersStatus
                    Filters = filters
                }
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

            let changed what =
                DeviceException(ErrorCode.ReaderChanged, $"{what} changed since it was read: read the reader again")

            let! v = session.TransactAsync(Requests.version (), ct)

            if not v.IsOk || Hex.format v.Data <> Hex.format device.Raw then
                raise (changed "the reader's model or firmware")

            let caps = Capabilities.ofDevice device
            // Throws for Z-2 desktop readers and unknown models.
            let frame = edited.ToWriteFrame(caps, policy)

            let! p = session.TransactAsync(Requests.readParams (), ct)

            if not p.IsOk || Hex.format p.Data <> Hex.format before.Raw then
                raise (changed "the stored parameter block")

            session.Note $"Write param: {Hex.format frame}"

            let! w = this.SendWriteAsync(frame, "Write param", ct)

            let! read = this.ReadBackAsync(Requests.readParams ())

            let (after: ParamBlock | null), (problem: string | null) =
                match read with
                | Ok r when r.IsOk && r.Data.Length >= 4 -> ParamBlock r.Data, null
                | Ok r when r.IsOk -> null, "the reply was too short"
                | Ok _ -> null, "the reader refused the read"
                | Error m -> null, m

            let mismatches, elsewhere =
                match after with
                | null -> [], []
                | a when w.IsOk -> ParamWrite.mismatches before frame a, ParamWrite.changedElsewhere before frame a
                | _ -> [], []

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
                    ReadBackProblem = problem
                }
        }

    /// One write (never retried). The session turns every failure after the send into WriteUnconfirmed.
    member private _.SendWriteAsync(frame: byte[], what: string, ct: CancellationToken) : Task<Reply> =
        task {
            try
                return! session.TransactAsync(frame, ct)
            with :? DeviceException as e when e.Code = ErrorCode.WriteUnconfirmed ->
                return
                    raise (
                        DeviceException(
                            ErrorCode.WriteUnconfirmed,
                            $"{what} was sent but not confirmed: the reader may or may not have stored it. "
                            + $"Read it again before anything else; the write is not repeated. ({e.Message})",
                            e
                        )
                    )
        }

    /// A read after a write already happened: not cancellable (the user must learn what the reader holds), and any
    /// failure becomes Error, so it cannot hide the write's outcome. The log keeps the full exception.
    member private _.ReadBackAsync(request: byte[]) : Task<Result<Reply, string>> =
        task {
            try
                let! r = session.TransactAsync(request, CancellationToken.None)
                return Ok r
            with e ->
                session.Note $"read-back after the write failed: {e}"
                return Error e.Message
        }

    /// A 2B read-back as a block, or null and why.
    static member private FilterBlockOf(read: Result<Reply, string>) : (FilterBlock | null) * (string | null) =
        match read with
        | Ok r when r.IsOk && r.Data.Length >= 32 -> FilterBlock r.Data, null
        | Ok r when r.IsOk -> null, "the reply was too short"
        | Ok _ -> null, "the reader refused the read"
        | Error m -> null, m

    /// Set filter with the TLV frame (models 15/16, B §3): read 28, 2A, 2B again and
    /// refuse if the reader or its filter block changed; send the TLV for `edited` after the interlocks,
    /// once; read 2B back and compare the switches.
    member this.WriteFiltersAsync
        (device: DeviceInfo, before: FilterBlock, edited: FilterSet, ct: CancellationToken)
        : Task<FilterWriteResult> =
        task {
            use! _lock = session.LockAsync ct

            let changed what =
                DeviceException(ErrorCode.ReaderChanged, $"{what} changed since it was read: read the reader again")

            let! v = session.TransactAsync(Requests.version (), ct)

            if not v.IsOk || Hex.format v.Data <> Hex.format device.Raw then
                raise (changed "the reader's model or firmware")

            let caps = Capabilities.ofDevice device
            let! p = session.TransactAsync(Requests.readParams (), ct)
            let protectedMode = p.IsOk && p.Data.Length >= 4 && (ParamBlock p.Data).Mode = 1
            let! f = session.TransactAsync(Requests.readFilters (), ct)
            let readBlock = f.IsOk && f.Data.Length >= 32 && (FilterBlock f.Data).HasValidHeader

            let plan = FilterPlan.decide device caps false (protectedMode && readBlock)

            // A model without the TLV write is the caller's mistake; a reader that left protected mode or lost
            // its block since the caller read it has changed.
            if (FilterPlan.decide device caps false true).Path <> FilterWritePath.Tlv then
                invalidOp $"no TLV filter write on this model: {plan.Reason}"

            if plan.Path <> FilterWritePath.Tlv then
                raise (changed $"the reader's state ({plan.Reason})")

            if Hex.format f.Data[0..31] <> Hex.format before.Raw then
                raise (changed "the filter block")

            let expected = edited.WithInterlocks()
            let frame = FilterWrite.tlv expected
            session.Note $"Set filter: {Hex.format frame}"
            let! w = this.SendWriteAsync(frame, "Set filter", ct)
            let! read = this.ReadBackAsync(Requests.readFilters ())

            let (after: FilterBlock | null), (problem: string | null) =
                match Reader.FilterBlockOf read with
                | null, p -> null, p
                | a, _ when not a.HasValidHeader ->
                    session.Note "the 2B read-back has no AA 55 header: not decoded"
                    null, "the block has no AA 55 header"
                | a, p -> a, p

            // Filter 1 is not in the TLV frame (the reader decides it), so it is not checked.
            let mismatches =
                match after with
                | null -> []
                | a when w.IsOk ->
                    FilterPlan.changes expected (a.Decode caps.ZeroInverted)
                    |> List.filter (fun c -> c.Field <> FilterPlan.caption FilterField.Filter1)
                | _ -> []

            return
                {
                    Frame = frame
                    ReplyStatus = w.Status
                    Before = before
                    Expected = expected
                    After = after
                    Mismatches = mismatches
                    ReadBackProblem = problem
                }
        }

    /// Automatic filter setup (2C 00, B §3): model 4's Set filter, or 13–16 when asked for. Reads 2B before and
    /// after (read-only, refused on some models) so the effect shows. Known so far: on a CP-Z-2 1.7.28 in master
    /// mode it sets bit 0x11.6 and check byte 0x1F (SPEC §8 row 19); other models are unmeasured.
    member this.AutoSetFiltersAsync(device: DeviceInfo, ct: CancellationToken) : Task<AutoSetResult> =
        task {
            use! _lock = session.LockAsync ct
            let! v = session.TransactAsync(Requests.version (), ct)

            if not v.IsOk || Hex.format v.Data <> Hex.format device.Raw then
                raise (
                    DeviceException(
                        ErrorCode.ReaderChanged,
                        "the reader's model or firmware changed since it was read: read the reader again"
                    )
                )

            let plan = FilterPlan.decide device (Capabilities.ofDevice device) true false

            if plan.Path <> FilterWritePath.AutoSet then
                invalidOp $"no 2C 00 here: {plan.Reason}"

            // Before: a refusal or silence (a model that may not implement 2B) leaves it null; a broken reply or a
            // lost link stops here, before anything is sent.
            let! before =
                task {
                    try
                        let! r = session.TransactAsync(Requests.readFilters (), ct)

                        return
                            if r.IsOk && r.Data.Length >= 32 then
                                (FilterBlock r.Data: FilterBlock | null)
                            else
                                null
                    with :? DeviceException as e when e.Code = ErrorCode.NoReply ->
                        session.Note $"2B before automatic setup: {e.Message}"
                        return null
                }

            let frame = Requests.filterAutoSet ()
            session.Note "automatic filter setup: 2C 00"
            let! w = this.SendWriteAsync(frame, "automatic filter setup", ct)
            let! read = this.ReadBackAsync(Requests.readFilters ())
            let after, problem = Reader.FilterBlockOf read

            return
                {
                    Frame = frame
                    ReplyStatus = w.Status
                    Before = before
                    After = after
                    ReadBackProblem = problem
                }
        }