using AIGameEngine.Contracts;
using System.Security.Cryptography;
using System.Text;
namespace AIGameEngine.Engine.Core;
/// <summary>
/// Unreal Enhanced Input形式の値モディファイアー。バインディングのデッドゾーンとスケールを適用した後、順番に処理する。
/// </summary>
public abstract record InputModifier{
    public abstract InputValue Apply(InputValue Value);
}
/// <summary>選択した軸を反転する。</summary>
public sealed record InputNegateModifier(bool X=true,bool Y=true):InputModifier{
    public override InputValue Apply(InputValue Value){
        float 選んだ値;
        if(this.X){
            選んだ値=-Value.X;
        }else{
            選んだ値=Value.X;
        }
        float 選んだ値2;
        if(this.Y){
            選んだ値2=-Value.Y;
        }else{
            選んだ値2=Value.Y;
        }
        return new(選んだ値,選んだ値2);
    }
}
/// <summary>XとYを入れ替える（UnrealのSwizzle Input Axis Values。順序はYXZ）。たとえばキーを前方軸へ割り当てる場合に使う。</summary>
public sealed record InputSwizzleModifier:InputModifier{
    public override InputValue Apply(InputValue Value)=>new(Value.Y,Value.X);
}
/// <summary>選択した軸を0にする（M0108）。XまたはYだけに使うマウス移動量を、UnrealのMouseX／MouseYのように扱う。</summary>
public sealed record InputMaskModifier(bool X=false,bool Y=false):InputModifier{
    public override InputValue Apply(InputValue Value){
        float 選んだ値2;
        if(this.X){
            選んだ値2=0;
        }else{
            選んだ値2=Value.X;
        }
        float 選んだ値;
        if(this.Y){
            選んだ値=0;
        }else{
            選んだ値=Value.Y;
        }
        return new(選んだ値2,選んだ値);
    }
}
public sealed record InputBinding(InputActionId ActionId,InputControl Control,IReadOnlyList<InputControl>?Chord=null,float DeadZone=0,float Scale=1,bool Reserved=false,IReadOnlyList<InputModifier>?Modifiers=null){
    public IReadOnlyList<InputControl>RequiredControls=>this.Chord??[];
    public IReadOnlyList<InputModifier>ValueModifiers=>this.Modifiers??[];
}
public sealed record InputContext(InputContextId Id,string Name,int Priority,IReadOnlyList<InputBinding>Bindings){
    public bool InitiallyActive{get;init;}=true;
}
public readonly record struct InputBindingOverride(InputContextId Context,InputActionId Action,InputControl Control);
public sealed class InputActionMap(IReadOnlyList<InputContext>Contexts,IReadOnlySet<InputActionId>?ReservedActions=null){
    public IReadOnlyList<InputContext>Contexts{get;}=Contexts;
    public IReadOnlySet<InputActionId>ReservedActions{get;}=ReservedActions??new HashSet<InputActionId>();
}
public sealed class InputServer{
    private Dictionary<InputContextId,InputContext>Contexts;
    private readonly Dictionary<InputContextId,InputContext>DefaultContexts;
    private Dictionary<(InputContextId Context,InputActionId Action),InputControl>Overrides=[];
    private readonly HashSet<InputContextId>ActiveContexts=[];
    private readonly HashSet<InputContextId>ConfiguredContexts=[];
    private readonly Dictionary<InputContextId,bool>StagedWorldContexts=[];
    private readonly HashSet<InputContextId>PreviousWorldContexts=[];
    private MonotonicTimestamp LastEventTimestamp;
    private readonly Dictionary<(InputDeviceId DeviceId,InputControl Control),InputValue>ControlValues=[];
    private readonly Dictionary<InputActionId,(InputContextId ContextId,InputDeviceId DeviceId,InputValue RawValue,InputValue Value)>ActiveActions=[];
    private readonly HashSet<InputActionId>ReservedActions;
    private readonly List<InputActionValue>Frame=[];
    private readonly Dictionary<InputControl,InputValue>RelativeFrame=[];
    public InputServer(InputActionMap Map){
        ArgumentNullException.ThrowIfNull(Map);
        this.Contexts=Map.Contexts.ToDictionary(static Context=>Context.Id);
        this.DefaultContexts=new(this.Contexts);
        this.ReservedActions=[.. Map.ReservedActions];
        if(this.Contexts.Count!=Map.Contexts.Count){throw new ArgumentException("Input context IDs must be unique.",nameof(Map));}
    }
    public IReadOnlyList<InputActionValue>CurrentFrame=>this.Frame;
    private readonly Dictionary<InputActionId,HoldClock>HoldClocks=[];
    /// <summary><see cref="ProcessEvents"/>の呼び出し回数（表示フレームごとに1回）を数える。保持時間は読み出し頻度によらず、各カウントにつき1回だけ進む。</summary>
    public ulong FrameNumber{get;private set;}
    /// <summary>
    /// ボタンアクションの押下継続時間。<c>Button.HeldSeconds</c>用（M0108）。押下フレームでは0を返し、次の各押下フレームで
    /// <paramref name="DeltaSeconds"/>を加える。解放フレームでは押下時間全体（そのフレーム分を含む）を返す（UnrealのCompleted／Canceled時のElapsedSeconds）。
    /// それ以外のフレームは0。1フレーム内で押下して離した場合は0。負または有限値でないdeltaは0として扱う。
    /// 同じ<see cref="FrameNumber"/>内で再度要求された場合は、進めず初回と同じ値を返すため、複数システムから同じ構造体を読み取れる。
    /// </summary>
    public float TrackHold(InputActionId ActionId,bool Held,bool Pressed,bool Released,float DeltaSeconds){
        if(!this.HoldClocks.TryGetValue(ActionId,out var Clock)){
            Clock=new HoldClock();
            this.HoldClocks[ActionId]=Clock;
        }
        if(Clock.HasAnswer&&Clock.AnsweredFrame==this.FrameNumber){return Clock.Answer;}
        float Delta;
        if(float.IsFinite(DeltaSeconds)&&DeltaSeconds>0){
            Delta=DeltaSeconds;
        }else{
            Delta=0;
        }
        var Result=0f;
        if(Released){
            if(Clock.Active){
                Result=Clock.Seconds+Delta;
            }else{
                Result=0;
            }
            Clock.Active=false;
            Clock.Seconds=0;
        }
        if(Held){
            if(Pressed||!Clock.Active){
                Clock.Active=true;
                Clock.Seconds=0;
                if(!Released){Result=0;}
            }else if(!Released){
                Clock.Seconds+=Delta;
                Result=Clock.Seconds;
            }
        }else if(!Released){
            Clock.Active=false;
            Clock.Seconds=0;
        }
        Clock.HasAnswer=true;
        Clock.AnsweredFrame=this.FrameNumber;
        Clock.Answer=Result;
        return Result;
    }
    private sealed class HoldClock{
        internal bool Active;
        internal float Seconds;
        internal bool HasAnswer;
        internal ulong AnsweredFrame;
        internal float Answer;
    }
    public static string ComputeActionHash(IEnumerable<InputActionValue>Values){
        ArgumentNullException.ThrowIfNull(Values);
        using var Stream=new MemoryStream();
        using(var Writer=new BinaryWriter(Stream,new UTF8Encoding(false),true)){
            foreach(var Value in Values){
                Writer.Write(Value.Timestamp.Ticks);
                WriteStableId(Writer,Value.WindowId.Value);
                WriteStableId(Writer,Value.DeviceId.Value);
                Writer.Write(Value.Sequence);
                WriteStableId(Writer,Value.ContextId.Value);
                WriteStableId(Writer,Value.ActionId.Value);
                Writer.Write((int)Value.Phase);
                Writer.Write(BitConverter.SingleToInt32Bits(Value.RawValue.X));
                Writer.Write(BitConverter.SingleToInt32Bits(Value.RawValue.Y));
                Writer.Write(BitConverter.SingleToInt32Bits(Value.Value.X));
                Writer.Write(BitConverter.SingleToInt32Bits(Value.Value.Y));
                Writer.Write((int)Value.ReleaseReason);
            }
        }
        return Convert.ToHexString(SHA256.HashData(Stream.GetBuffer().AsSpan(0,checked((int)Stream.Length))));
    }
    /// <summary>
    /// アクションの現在値（UnrealのAction Value）。最優先の有効なコンテキストでバインドされた、すべてのバインディングの値を合計する。
    /// 各値にはデッドゾーン、スケール、モディファイアーを適用する。保持型コントロールは保持値、相対型コントロールは
    /// 直近の<see cref="ProcessEvents"/>呼び出し以降に累積した値を寄与させる。
    /// </summary>
    public InputValue ReadValue(InputActionId ActionId){
        var Context=this.Contexts.Values
            .Where(Context=>this.ActiveContexts.Contains(Context.Id)&&Context.Bindings.Any(Binding=>Binding.ActionId==ActionId))
            .OrderByDescending(static Context=>Context.Priority).ThenBy(static Context=>Context.Id.ToString(),StringComparer.Ordinal).FirstOrDefault();
        if(Context is null){return InputValue.Zero;}
        float X=0;
        float Y=0;
        foreach(var Binding in Context.Bindings){
            if(Binding.ActionId!=ActionId){continue;}
            if(this.ActiveContexts.Count>1&&this.ResolveContext(Binding.Control)?.Id!=Context.Id){continue;}
            if(!Binding.RequiredControls.All(Required=>this.ControlValues.Any(Pair=>Pair.Key.Control==Required&&!Pair.Value.IsZero))){continue;}
            InputValue Raw;
            if(IsRelative(Binding.Control)){
                Raw=this.RelativeFrame.GetValueOrDefault(Binding.Control);
            }else{
                Raw=this.ControlValues.Where(Pair=>Pair.Key.Control==Binding.Control).Select(static Pair=>Pair.Value).FirstOrDefault();
            }
            if(Raw.IsZero){continue;}
            var Value=Transform(Raw,Binding);
            X+=Value.X;
            Y+=Value.Y;
        }
        return new InputValue(X,Y);
    }
    private static bool IsRelative(InputControl Control)=>Control.Kind is InputControlKind.RelativeAxis1D or InputControlKind.RelativeAxis2D;
    public void ProcessEvents(IEnumerable<InputEvent>Events){
        ArgumentNullException.ThrowIfNull(Events);
        this.FrameNumber++;
        this.Frame.Clear();
        this.RelativeFrame.Clear();
        this.ApplyWorldContexts();
        foreach(var EventValue in Events.OrderBy(static Value=>Value.Timestamp.Ticks).ThenBy(static Value=>Value.DeviceId.ToString(),StringComparer.Ordinal).ThenBy(static Value=>Value.Sequence)){
            if(EventValue.Timestamp>this.LastEventTimestamp){this.LastEventTimestamp=EventValue.Timestamp;}
            if(EventValue.Kind==InputEventKind.Disconnected){
                this.ReleaseDevice(EventValue);
                continue;
            }
            if(EventValue.Kind==InputEventKind.Connected){continue;}
            if(IsRelative(EventValue.Control)){
                // 増分値はReadValue経由でのみ読み取り、保持状態にはならない。
                var Sum=this.RelativeFrame.GetValueOrDefault(EventValue.Control);
                this.RelativeFrame[EventValue.Control]=new InputValue(Sum.X+EventValue.Value.X,Sum.Y+EventValue.Value.Y);
                continue;
            }
            var Key=(EventValue.DeviceId,EventValue.Control);
            if(EventValue.Kind==InputEventKind.Pressed&&this.ControlValues.TryGetValue(Key,out var Existing)&&!Existing.IsZero){continue;}
            InputValue Raw;
            if(EventValue.Kind==InputEventKind.Released){
                Raw=InputValue.Zero;
            }else{
                Raw=EventValue.Value;
            }
            if(Raw.IsZero){this.ControlValues.Remove(Key);}else{this.ControlValues[Key]=Raw;}
            this.Evaluate(EventValue,Raw);
        }
    }
    public void SetContextActive(InputContextId ContextId,bool Active,MonotonicTimestamp Timestamp){
        if(!this.Contexts.ContainsKey(ContextId)){throw new KeyNotFoundException($"Unknown input context: {ContextId}");}
        this.Frame.Clear();
        if(Active){this.ConfiguredContexts.Add(ContextId);}else{this.ConfiguredContexts.Remove(ContextId);}
        if(!this.PreviousWorldContexts.Contains(ContextId)){this.ChangeContextActive(ContextId,Active,Timestamp);}
    }
    /// <summary>次の入力フレームにワールドが指定する状態。同じコンテキストを要求する Entity が複数ある場合は一つでも有効なら有効とする。</summary>
    public void StageWorldContext(string Name,bool Active){
        InputContext?Match=null;
        foreach(var Context in this.Contexts.Values){
            if(!string.Equals(Context.Name,Name,StringComparison.Ordinal)){continue;}
            if(Match!=null){throw new InvalidOperationException($"Input context name is ambiguous: {Name}");}
            Match=Context;
        }
        if(Match==null){throw new KeyNotFoundException($"Unknown input context: {Name}");}
        this.StagedWorldContexts[Match.Id]=Active||this.StagedWorldContexts.GetValueOrDefault(Match.Id);
    }
    private void ApplyWorldContexts(){
        if(this.StagedWorldContexts.Count==0&&this.PreviousWorldContexts.Count==0){return;}
        foreach(var Id in this.PreviousWorldContexts.Concat(this.StagedWorldContexts.Keys).Distinct().OrderBy(static Id=>Id.Value)){
            bool Active;
            if(this.StagedWorldContexts.TryGetValue(Id,out var Staged)){
                Active=Staged;
            }else{
                Active=this.ConfiguredContexts.Contains(Id);
            }
            this.ChangeContextActive(Id,Active,this.LastEventTimestamp);
        }
        this.PreviousWorldContexts.Clear();
        this.PreviousWorldContexts.UnionWith(this.StagedWorldContexts.Keys);
        this.StagedWorldContexts.Clear();
    }
    private void ChangeContextActive(InputContextId ContextId,bool Active,MonotonicTimestamp Timestamp){
        if(Active){
            if(!this.ActiveContexts.Add(ContextId)){return;}
            var Activated=this.Contexts[ContextId];
            foreach(var Pair in this.ActiveActions.OrderBy(static Pair=>Pair.Key.ToString(),StringComparer.Ordinal).ToArray()){
                var Previous=this.Contexts[Pair.Value.ContextId];
                var PreviousBinding=Previous.Bindings.FirstOrDefault(Binding=>Binding.ActionId==Pair.Key);
                if(PreviousBinding is null||!Activated.Bindings.Any(Binding=>Binding.Control==PreviousBinding.Control)||
                    this.ResolveContext(PreviousBinding.Control)?.Id!=ContextId){continue;}
                this.Frame.Add(new InputActionValue(Timestamp,default,Pair.Value.DeviceId,0,Pair.Value.ContextId,Pair.Key,InputActionPhase.Canceled,Pair.Value.RawValue,InputValue.Zero,InputReleaseReason.ContextChanged));
                this.ActiveActions.Remove(Pair.Key);
            }
            return;
        }
        if(!this.ActiveContexts.Remove(ContextId)){return;}
        foreach(var Pair in this.ActiveActions.Where(Pair=>Pair.Value.ContextId==ContextId).OrderBy(static Pair=>Pair.Key.ToString(),StringComparer.Ordinal).ToArray()){
            this.Frame.Add(new InputActionValue(Timestamp,default,Pair.Value.DeviceId,0,ContextId,Pair.Key,InputActionPhase.Canceled,Pair.Value.RawValue,InputValue.Zero,InputReleaseReason.ContextChanged));
            this.ActiveActions.Remove(Pair.Key);
        }
    }
    private InputContext?ResolveContext(InputControl Control)=>this.Contexts.Values
        .Where(Context=>this.ActiveContexts.Contains(Context.Id)&&Context.Bindings.Any(Binding=>Binding.Control==Control||Binding.RequiredControls.Contains(Control)))
        .OrderByDescending(static Context=>Context.Priority).ThenBy(static Context=>Context.Id.ToString(),StringComparer.Ordinal).FirstOrDefault();
    public bool TryRebind(InputContextId ContextId,InputActionId ActionId,InputControl Control,out string Error){
        var Updated=this.GetBindingOverrides().Where(Entry=>Entry.Context!=ContextId||Entry.Action!=ActionId)
            .Append(new InputBindingOverride(ContextId,ActionId,Control));
        return this.TryApplyBindingOverrides(Updated,out Error);
    }
    public InputBindingOverride[]GetBindingOverrides()=>this.Overrides
        .OrderBy(static Entry=>Entry.Key.Context.Value).ThenBy(static Entry=>Entry.Key.Action.Value)
        .Select(static Entry=>new InputBindingOverride(Entry.Key.Context,Entry.Key.Action,Entry.Value)).ToArray();
    /// <summary>完全な設定を適用する。省略したアクションは宣言時の割り当てへ戻す。</summary>
    public bool TryApplyBindingOverrides(IEnumerable<InputBindingOverride>Bindings,out string Error){
        ArgumentNullException.ThrowIfNull(Bindings);
        var Requested=new Dictionary<(InputContextId Context,InputActionId Action),InputControl>();
        foreach(var Entry in Bindings){
            if(!Entry.Control.IsValid||!Enum.IsDefined(Entry.Control.DeviceKind)||!Enum.IsDefined(Entry.Control.Kind)){
                Error="Invalid input control.";return false;
            }
            if(!this.DefaultContexts.TryGetValue(Entry.Context,out var Context)){Error="Unknown input context.";return false;}
            if(!Context.Bindings.Any(Binding=>Binding.ActionId==Entry.Action)){Error="Unknown input action.";return false;}
            if(this.ReservedActions.Contains(Entry.Action)||Context.Bindings.Any(Binding=>Binding.ActionId==Entry.Action&&Binding.Reserved)){
                Error="The action is reserved.";return false;
            }
            if(!Requested.TryAdd((Entry.Context,Entry.Action),Entry.Control)){Error="Repeated input binding override.";return false;}
        }
        var Next=new Dictionary<InputContextId,InputContext>(this.DefaultContexts);
        foreach(var Group in Requested.GroupBy(static Entry=>Entry.Key.Context)){
            var Context=Next[Group.Key];
            var Updated=Context.Bindings.Select(Binding=>{InputBinding 選んだ値3;
            if(Requested.TryGetValue((Group.Key,Binding.ActionId),out var Control)){
                選んだ値3=Binding with{Control=Control};
            }else{
                選んだ値3=Binding;
            }
            return 選んだ値3;}).ToArray();
            foreach(var Entry in Group){
                if(Updated.Any(Binding=>Binding.ActionId!=Entry.Key.Action&&Binding.Control==Entry.Value)){
                    Error="Input binding collision.";return false;
                }
            }
            Next[Group.Key]=Context with{Bindings=Updated};
        }
        foreach(var Active in this.ActiveActions.OrderBy(static Entry=>Entry.Key.Value).ToArray()){
            var Key=(Active.Value.ContextId,Active.Key);
            if(this.Overrides.GetValueOrDefault(Key)==Requested.GetValueOrDefault(Key)){continue;}
            this.ActiveActions.Remove(Active.Key);
            this.Frame.Add(new InputActionValue(this.LastEventTimestamp,default,Active.Value.DeviceId,0,Key.ContextId,Active.Key,
                InputActionPhase.Canceled,Active.Value.RawValue,InputValue.Zero,InputReleaseReason.Rebound));
        }
        this.Contexts=Next;
        this.Overrides=Requested;
        Error=string.Empty;
        return true;
    }
    private void Evaluate(InputEvent EventValue,InputValue Raw){
        var Context=this.ResolveContext(EventValue.Control);
        if(Context is null){return;}
        foreach(var Binding in Context.Bindings.Where(Binding=>Binding.Control==EventValue.Control||Binding.RequiredControls.Contains(EventValue.Control)).OrderBy(static Binding=>Binding.ActionId.ToString(),StringComparer.Ordinal)){
                InputValue BindingRaw;
                if(Binding.Control==EventValue.Control){
                    BindingRaw=Raw;
                }else{
                    BindingRaw=this.ControlValues.Where(Pair=>Pair.Key.Control==Binding.Control).Select(static Pair=>Pair.Value).FirstOrDefault();
                }
                var ChordSatisfied=Binding.RequiredControls.All(Required=>this.ControlValues.Any(Pair=>Pair.Key.Control==Required&&!Pair.Value.IsZero));
                InputValue Value;
                if(ChordSatisfied){
                    Value=Transform(BindingRaw,Binding);
                }else{
                    Value=InputValue.Zero;
                }
                var WasActive=this.ActiveActions.TryGetValue(Binding.ActionId,out var Active);
                if(Value.IsZero){
                    if(WasActive){
                        InputReleaseReason Reason;
                        if(EventValue.ReleaseReason==InputReleaseReason.None){
                            Reason=InputReleaseReason.PhysicalRelease;
                        }else{
                            Reason=EventValue.ReleaseReason;
                        }
                        this.Frame.Add(new InputActionValue(EventValue.Timestamp,EventValue.WindowId,EventValue.DeviceId,EventValue.Sequence,Context.Id,Binding.ActionId,InputActionPhase.Canceled,BindingRaw,Value,Reason));
                        this.ActiveActions.Remove(Binding.ActionId);
                    }
                    continue;
                }
                InputActionPhase Phase;
                if(WasActive){
                    Phase=InputActionPhase.Performed;
                }else{
                    Phase=InputActionPhase.Started;
                }
                if(WasActive&&Active.Value==Value){continue;}
                this.ActiveActions[Binding.ActionId]=(Context.Id,EventValue.DeviceId,BindingRaw,Value);
                this.Frame.Add(new InputActionValue(EventValue.Timestamp,EventValue.WindowId,EventValue.DeviceId,EventValue.Sequence,Context.Id,Binding.ActionId,Phase,BindingRaw,Value));
        }
    }
    private void ReleaseDevice(InputEvent EventValue){
        foreach(var Key in this.ControlValues.Keys.Where(Key=>Key.DeviceId==EventValue.DeviceId).ToArray()){this.ControlValues.Remove(Key);}
        foreach(var Pair in this.ActiveActions.Where(Pair=>Pair.Value.DeviceId==EventValue.DeviceId).OrderBy(static Pair=>Pair.Key.ToString(),StringComparer.Ordinal).ToArray()){
            InputReleaseReason 選んだ値;
            if(EventValue.ReleaseReason==InputReleaseReason.None){
                選んだ値=InputReleaseReason.DeviceRemoved;
            }else{
                選んだ値=EventValue.ReleaseReason;
            }
            this.Frame.Add(new InputActionValue(EventValue.Timestamp,EventValue.WindowId,EventValue.DeviceId,EventValue.Sequence,Pair.Value.ContextId,Pair.Key,InputActionPhase.Canceled,Pair.Value.RawValue,InputValue.Zero,選んだ値));
            this.ActiveActions.Remove(Pair.Key);
        }
    }
    private static InputValue Transform(InputValue Raw,InputBinding Binding){
        var Value=TransformRaw(Raw,Binding);
        foreach(var Modifier in Binding.ValueModifiers){Value=Modifier.Apply(Value);}
        return Value;
    }
    private static InputValue TransformRaw(InputValue Raw,InputBinding Binding){
        static float Apply(float Value,float DeadZone,float Scale){
            var Magnitude=Math.Abs(Value);
            if(Magnitude<=DeadZone){return 0;}
            float Normalized;
            if(DeadZone>=1){
                Normalized=0;
            }else{
                Normalized=(Magnitude-DeadZone)/(1-DeadZone);
            }
            return MathF.CopySign(Normalized*Scale,Value);
        }
        if(Binding.Control.Kind is InputControlKind.Axis2D or InputControlKind.RelativeAxis2D){
            var Magnitude=MathF.Sqrt(Raw.X*Raw.X+Raw.Y*Raw.Y);
            if(Magnitude<=Binding.DeadZone||Magnitude==0){return InputValue.Zero;}
            float Normalized;
            if(Binding.DeadZone>=1){
                Normalized=0;
            }else{
                Normalized=(Magnitude-Binding.DeadZone)/(1-Binding.DeadZone);
            }
            var Factor=Normalized*Binding.Scale/Magnitude;
            return new InputValue(Raw.X*Factor,Raw.Y*Factor);
        }
        if(Binding.Control.Kind==InputControlKind.Button){
            if(Raw.IsZero){
                return InputValue.Zero;
            }else{
                return new InputValue(Binding.Scale,0);
            }
        }
        return Binding.Control.Kind switch{
            InputControlKind.Axis1D or InputControlKind.RelativeAxis1D=>new InputValue(Apply(Raw.X,Binding.DeadZone,Binding.Scale),0),
            _=>InputValue.Zero,
        };
    }
    private static void WriteStableId(BinaryWriter Writer,StableId Value){
        Writer.Write(Value.ToString());
    }
}
