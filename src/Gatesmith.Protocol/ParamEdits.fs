namespace Gatesmith.Protocol

open System

/// One setting to change: a field and its new value as ParamFields.value reads it (0 or 1 for a switch, the list
/// index for a choice, milliseconds for the open time).
type ParamEdit = { Field: ParamField; Value: int }

/// A parameter write worked out from edits: the block they make, the frame it sends under a policy, every field
/// that frame sets, what the reader should hold after it, and the edits it does not set as asked (the compatible
/// write sends an open time of 0 as 100 ms).
type ParamPlan =
    {
        Before: ParamBlock
        Edits: ParamEdit[]
        Edited: ParamBlock
        Frame: byte[]
        Changes: ParamChange[]
        Expected: ParamBlock
        Unmet: ParamEdit[]
    }

/// The settings the original configurator offers for a model and firmware, and the values each takes (A §3). Its
/// full-path write keeps some hidden settings as read (Lock and Lock polarity on models 0/1/2/4; Wiegand no parity on
/// 0, 4, 13–16 and on 1/2 before build 10) and drops others (Convert for Z5000, HID analysis); the short path (models
/// 6/7) keeps only protocol, interface, Restrict TM, HID analysis and RS-485. Not offered: the RS-485/RS-232 switch
/// the original shows with interface 2 (A §3.4); every write keeps it as read.
[<RequireQualifiedAccess>]
module ParamEdits =

    /// Longest open time: two bytes of 100 ms steps.
    [<Literal>]
    let MaxOpenTimeMs = 6553500

    /// The settings offered for this reader and block, in display order. Empty where Gatesmith does not write
    /// parameters (Z-2 desktop readers, unknown models); the open time also needs its bytes in the block.
    [<CompiledName("Offered")>]
    let offered (device: DeviceInfo) (block: ParamBlock) : ParamField[] =
        let caps = Capabilities.ofDevice device

        if not caps.ReadsParams || caps.WritePath = WritePath.Blocked then
            [||]
        else
            [|
                ParamField.Protocol

                // Matrix6EH has no interface choice (A §3.1).
                if not (device.Is Model.Matrix6Eh) then
                    ParamField.Interface

                if caps.WritePath = WritePath.Full then
                    ParamField.CodeType
                    ParamField.ReverseCode

                ParamField.RestrictTm

                if caps.WiegandNoParityVisible then
                    ParamField.WiegandNoParity

                if caps.Bcc7UidVisible then
                    ParamField.Bcc7Uid

                if caps.HidAnalysisVisible then
                    ParamField.HidAnalysis

                if caps.LockVisible then
                    ParamField.Lock
                    ParamField.LockPolarity

                if caps.OpenTimeVisible && (ParamFields.value block ParamField.OpenTime).HasValue then
                    ParamField.OpenTime
            |]

    /// The values a setting takes on this reader: list indexes for a choice, 0 and 1 for a switch. Empty for the
    /// open time, which takes 0..MaxOpenTimeMs in steps of 100 (the compatible write sends 0 as 100 ms; only
    /// `KeepZeroOpenTime` sends it as 0), and for fields no setting covers. UART / RS-485 (interface 2) is offered
    /// only on CPZ2EH, the one model whose list labels it (A §3.1; open elsewhere, A §7).
    [<CompiledName("Choices")>]
    let choices (device: DeviceInfo) (field: ParamField) : int[] =
        match field with
        | ParamField.Protocol -> [| 0 .. (Capabilities.ofDevice device).WiegandCount - 1 |]
        | ParamField.Interface when device.Is Model.Matrix6Eh -> [||]
        | ParamField.Interface when device.Is Model.Cpz2Eh -> [| 0; 1; 2; 3 |]
        | ParamField.Interface -> [| 0; 1; 3 |]
        | ParamField.CodeType -> [| 0..3 |]
        | ParamField.ReverseCode
        | ParamField.RestrictTm
        | ParamField.WiegandNoParity
        | ParamField.Bcc7Uid
        | ParamField.HidAnalysis
        | ParamField.Lock
        | ParamField.LockPolarity -> [| 0; 1 |]
        | _ -> [||]

    /// The value is one the setting takes on this reader (whether the setting is offered is not checked).
    let private valueOk (device: DeviceInfo) (e: ParamEdit) =
        match e.Field with
        | ParamField.OpenTime -> e.Value >= 0 && e.Value <= MaxOpenTimeMs && e.Value % 100 = 0
        | f -> Array.contains e.Value (choices device f)

    /// Whether `apply` takes the edit: a setting offered for this reader and block, with a value it takes.
    [<CompiledName("Takes")>]
    let takes (device: DeviceInfo) (block: ParamBlock) (e: ParamEdit) =
        Array.contains e.Field (offered device block) && valueOk device e

    let private set (block: ParamBlock) (field: ParamField) (v: int) =
        let on = v = 1

        match field with
        | ParamField.Protocol -> block.WithProtocol v
        | ParamField.Interface -> block.WithInterface v
        | ParamField.CodeType -> block.WithCodeType v
        | ParamField.ReverseCode -> block.WithReverseCode on
        | ParamField.RestrictTm -> block.WithRestrictTm on
        | ParamField.WiegandNoParity -> block.WithWiegandNoParity on
        | ParamField.Bcc7Uid -> block.WithBcc7Uid on
        | ParamField.HidAnalysis -> block.WithHidAnalysis on
        | ParamField.Lock -> block.WithLock on
        | ParamField.LockPolarity -> block.WithLockPolarity on
        | ParamField.OpenTime -> block.WithOpenTime100ms(v / 100)
        | _ -> invalidArg (nameof field) $"{ParamFields.caption field} is not a setting"

    /// The block with the edits made, in order. Throws ArgumentException for a setting this reader does not offer
    /// or a value it does not take: nothing is rounded here (the write frame may still change a value, see
    /// `choices`).
    [<CompiledName("Apply")>]
    let apply (device: DeviceInfo) (block: ParamBlock) (edits: ParamEdit seq) : ParamBlock =
        let here = offered device block

        let edit (b: ParamBlock) (e: ParamEdit) =
            let name = ParamFields.caption e.Field

            if not (Array.contains e.Field here) then
                invalidArg
                    (nameof edits)
                    $"{name}: {ModelName.ofDevice device} firmware {device.Firmware} does not offer this setting"

            if not (valueOk device e) then
                let takes =
                    match e.Field with
                    | ParamField.OpenTime -> $"0..{MaxOpenTimeMs} ms in steps of 100"
                    | f -> String.Join(", ", choices device f)

                invalidArg (nameof edits) $"{name} takes {takes}, not {e.Value}"

            set b e.Field e.Value

        Seq.fold edit block edits

    /// The edits that turn `before` into `target`, field by field, so a restore passes the same checks as an edit.
    /// Left out: fields not offered here (mode and master key, RS-485, unused bits, check and unknown bytes, and
    /// settings this reader does not show, such as HID analysis on the full path), values this reader does not take,
    /// and fields `target` lacks. The caller lists what still differs.
    [<CompiledName("Between")>]
    let between (device: DeviceInfo) (before: ParamBlock) (target: ParamBlock) : ParamEdit[] =
        [|
            for f in offered device before do
                let a, b = ParamFields.value before f, ParamFields.value target f

                if b.HasValue && a <> b then
                    let e = { Field = f; Value = b.Value }

                    if valueOk device e then
                        e
        |]

    /// The write `edits` make on `before` under `policy`. Throws as `apply` does.
    [<CompiledName("Plan")>]
    let plan (device: DeviceInfo) (before: ParamBlock) (edits: ParamEdit seq) (policy: WritePolicy) : ParamPlan =
        let edits = Array.ofSeq edits
        let edited = apply device before edits
        let frame = edited.ToWriteFrame(Capabilities.ofDevice device, policy)
        let expected = ParamWrite.expectedAfter before frame

        {
            Before = before
            Edits = edits
            Edited = edited
            Frame = frame
            Changes = ParamWrite.changes before frame
            Expected = expected
            Unmet =
                edits
                |> Array.filter (fun e -> ParamFields.value expected e.Field <> Nullable e.Value)
        }