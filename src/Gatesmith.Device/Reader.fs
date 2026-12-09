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
        /// V15 itself would have sent 2B here (models 1/2/15/16 in protected mode).
        V15WouldReadFilters: bool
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

/// Operations built from the protocol core. Each holds the session lock for its whole run.
[<Sealed>]
type Reader(session: Session) =

    member _.Session = session

    /// 28 → 2A (status checked, unlike V15) → 2B where V15 would read it, or always with `probeFilters`.
    member _.ReadAllAsync(probeFilters: bool, ct: CancellationToken) : Task<ReadResult> =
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

            if caps.ReadsParams then
                let! r = session.TransactAsync(Requests.readParams (), ct)
                paramsStatus <- Nullable r.Status

                if r.IsOk && r.Data.Length >= 4 then
                    block <- ParamBlock r.Data

            let v15Filters =
                match block with
                | null -> false
                | b -> caps.V15ReadsFilters && b.Mode = 1

            let mutable filtersStatus = Nullable()
            let mutable filters: FilterBlock | null = null

            if v15Filters || probeFilters then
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
                    V15WouldReadFilters = v15Filters
                    FiltersStatus = filtersStatus
                    Filters = filters
                }
        }

    /// 5E slots 0..31, stopping at the first refusal as V15's test loop does. Read-only.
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