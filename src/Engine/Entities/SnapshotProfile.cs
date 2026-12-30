using System.Numerics;
using System.Text.Json;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;

namespace AIGameEngine.Entities;

/// <summary>同じワールドを別の固定精度で生成した時の型 ID とアーキタイプキーを対応付ける。</summary>
public sealed class EcsSnapshotProfileSchema(int Bits){
    private readonly Dictionary<string,string>ArchetypeKeys=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string>ComponentIds=new(StringComparer.Ordinal);
    private string Fingerprint=string.Empty;
    public readonly int Bits=Bits;

    /// <param name="Bits">元の精度。</param>
    /// <param name="Current">形の要約値に入る構成。</param>
    /// <param name="SourceDescriptors">今の部品から、元の精度の部品を引く。</param>
    /// <param name="Uncounted">対応付けるが、形の要約値には入れない構成。</param>
    public static EcsSnapshotProfileSchema?Create(int Bits,EcsSnapshotArchetypeDescriptor[] Current,Dictionary<EcsSnapshotComponentDescriptor,EcsSnapshotComponentDescriptor> SourceDescriptors,EcsSnapshotArchetypeDescriptor[]?Uncounted=null){
        var Map=new EcsSnapshotProfileSchema(Bits);
        var SourceArchetypes=new EcsSnapshotArchetypeDescriptor[Current.Length];
        for(var Index=0;Index<Current.Length+(Uncounted?.Length??0);Index++){
            var Target=Index<Current.Length?Current[Index]:Uncounted![Index-Current.Length];
            var Components=new EcsSnapshotComponentDescriptor[Target.Components.Count];
            for(var I=0;I<Components.Length;I++){
                var Component=Target.Components[I];
                var Source=SourceDescriptors.GetValueOrDefault(Component,Component);
                if(Map.ComponentIds.TryGetValue(Source.TypeId,out var Previous)&&Previous!=Component.TypeId){return null;}
                Map.ComponentIds[Source.TypeId]=Component.TypeId;
                Components[I]=Source;
            }
            var Archetype=EcsSnapshotArchetypeDescriptor.Create(Components);
            if(!Map.ArchetypeKeys.TryAdd(Archetype.Key,Target.Key)){return null;}
            if(Index<SourceArchetypes.Length){SourceArchetypes[Index]=Archetype;}
        }
        Map.Fingerprint=EcsSnapshotSchema.ComputeFingerprint(SourceArchetypes);
        return Map;
    }

    public string?ArchetypeKey(string Source)=>this.ArchetypeKeys.GetValueOrDefault(Source);
    public string?ComponentId(string Source)=>this.ComponentIds.GetValueOrDefault(Source);

    public static bool TryRead(ReadOnlySpan<byte> Artifact,EcsSnapshotProfileSchema?[] Profiles,out EcsSnapshotProfileSchema? Profile,out EcsSnapshotDocument? Document,ref EcsSnapshotError Error){
        Profile=null;Document=null;
        foreach(var Candidate in Profiles){
            if(Candidate is null){continue;}
            if(EcsSnapshotArtifactCodec.TryRead(Artifact,Candidate.Fingerprint,out Document,out var Failure)){Profile=Candidate;return true;}
            if(Failure.Code!=EcsSnapshotErrorCode.SchemaMismatch){Error=Failure;return false;}
        }
        return false;
    }
}

/// <summary>旧形式が保存する長さの二乗を元の固定精度で検証し、復元先の成分から再計算する。</summary>
public sealed class EcsSnapshotProfileValues(int Bits){
    // スキーマで識別できるのは総ビット数まで。全成分・全 Entity に共通する小数部の桁数だけを候補に残す。
    private readonly bool[]Rejected=Bits==0?[]:new bool[Bits-1];
    public bool ForeignProfile=>Bits!=0;
    public bool ValuesRounded{get;private set;}
    public void CompareValue(JsonElement Source,string Converted){
        if(!this.ValuesRounded&&Source.GetString()!=Converted){this.ValuesRounded=true;}
    }

    public LogicalScalar ReadScalar(JsonElement Element){
        var Source=this.ReadSource(Element,out var Bytes);
        if(!LogicalScalar.TryReadCanonical(Bytes,out var Result)){throw new JsonException("Snapshot number is outside the selected range.");}
        var Any=false;
        for(var Fraction=0;Fraction<this.Rejected.Length;Fraction++){
            if(this.Rejected[Fraction]){continue;}
            if(this.Fits(Source,Fraction)){Any=true;}else{this.Rejected[Fraction]=true;}
        }
        if(!Any){throw new JsonException("Snapshot coordinates cannot share the source fixed profile.");}
        return Result;
    }

    public LogicalScalar ReadSquaredLength(JsonElement Element,bool Quaternion){
        string[] Names=Quaternion?["R","U","F","W"]:["R","U","F"];
        var Components=new Dyadic[Names.Length];
        var Result=LogicalScalar.Zero;
        for(var Index=0;Index<Names.Length;Index++){
            var Field=Element.GetProperty(Names[Index]);
            Components[Index]=this.ReadSource(Field,out var Bytes);
            if(!LogicalScalar.TryReadCanonical(Bytes,out var Value)){throw new JsonException("Snapshot coordinate is outside the selected range.");}
            Result+=Value*Value;
        }
        var Stored=this.ReadSource(Element.GetProperty("LengthSquared"),out _);
        var Any=false;
        for(var Fraction=0;Fraction<this.Rejected.Length;Fraction++){
            if(this.Rejected[Fraction]){continue;}
            if(this.Matches(Components,Stored,Fraction)){Any=true;}
            else{this.Rejected[Fraction]=true;}
        }
        if(!Any){throw new JsonException("Squared length does not match the coordinates in the source fixed profile.");}
        return Result;
    }

    private readonly struct Dyadic{
        [ExternalNumericAdapter]
        public BigInteger Raw{get;private init;}
        public int Fraction{get;private init;}
        [ExternalNumericAdapter]
        public static Dyadic FromBytes(ReadOnlySpan<byte> Raw,int Fraction)=>new(){Raw=new BigInteger(Raw),Fraction=Fraction};
    }

    private Dyadic ReadSource(JsonElement Field,out byte[] Bytes){
        Bytes=EcsSnapshotValueCodec.ReadNumber(Field);
        // 約分済みの二進有理数 n/2^k は、正規の十進表記にちょうど k 桁の小数部を持つ。
        var Text=Field.GetString()!;
        var Dot=Text.IndexOf('.');
        var Fraction=Dot<0?0:Text.Length-Dot-1;
        Span<byte> Raw=stackalloc byte[Bits/8];
        if(!NumericValueCodec.TryReadFixed(Bytes,Fraction,Raw)){throw new JsonException("Snapshot coordinate is outside the source fixed range.");}
        return Dyadic.FromBytes(Raw,Fraction);
    }

    [ExternalNumericAdapter]
    private bool Matches(Dyadic[] Components,Dyadic Stored,int Fraction){
        if(!this.Fits(Stored,Fraction)){return false;}
        BigInteger Sum=0;
        foreach(var Component in Components){
            if(!this.Fits(Component,Fraction)){return false;}
            var Square=Component.Raw*Component.Raw;
            var Shift=2*Component.Fraction-Fraction;
            if(Shift<=0){Sum+=Square<<-Shift;continue;}
            var Divisor=BigInteger.One<<Shift;
            var Rounded=BigInteger.DivRem(Square,Divisor,out var Remainder);
            if(Remainder*2>Divisor||(Remainder*2==Divisor&&!Rounded.IsEven)){Rounded++;}
            Sum+=Rounded;
        }
        return Sum==Stored.Raw<<(Fraction-Stored.Fraction);
    }

    [ExternalNumericAdapter]
    private bool Fits(Dyadic Value,int Fraction)=>Fraction>=Value.Fraction&&
        (Value.Raw.IsZero||Value.Raw.GetBitLength()+Fraction-Value.Fraction<Bits);
}
