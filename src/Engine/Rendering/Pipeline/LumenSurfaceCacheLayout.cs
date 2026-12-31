using System.Numerics;

namespace AIGameEngine.Rendering.Pipeline;

/// <summary>
/// サーフェスキャッシュのカードアトラス（ADR-0078/M0111）。<see cref="MinimumCardTexels"/> から <see cref="PageTexels"/> まで、辺の
/// 長さが 2 の累乗であるカードを、<see cref="PageTexels"/>^2 のページにサイズごとに格納する。割り当てと解放は最悪でも O(ページ数) で、断片化解消は不要。最後のカードが解放されたページは空きページへ戻す。
/// </summary>
public sealed class LumenCardAtlas{
    public const int PageTexels=128;
    public const int MinimumCardTexels=8;
    private readonly int PagesPerSide;
    private readonly (int Width,int Height)[]PageClass;
    private readonly bool[][]PageSlots;
    private readonly int[]PageUsed;
    private readonly Stack<int>FreePages=new();
    private readonly Dictionary<(int Width,int Height),List<int>>OpenPages=[];

    public LumenCardAtlas(int AtlasTexels){
        if(AtlasTexels<PageTexels||AtlasTexels%PageTexels!=0){
            throw new ArgumentOutOfRangeException(nameof(AtlasTexels),"The atlas must be a whole number of pages.");
        }
        this.AtlasTexels=AtlasTexels;
        this.PagesPerSide=AtlasTexels/PageTexels;
        var Pages=this.PagesPerSide*this.PagesPerSide;
        this.PageClass=new(int,int)[Pages];
        this.PageSlots=new bool[Pages][];
        this.PageUsed=new int[Pages];
        for(var Page=Pages-1;Page>=0;Page--){
            this.FreePages.Push(Page);
        }
    }

    public int AtlasTexels{get;}
    public int PageCount=>this.PagesPerSide*this.PagesPerSide;
    public int FreePageCount=>this.FreePages.Count;

    /// <summary>カードサイズを割り当て可能か。両辺がページ内に収まる 2 の累乗である必要がある。</summary>
    public static bool IsValidSize(int Width,int Height)=>IsPowerOfTwoInRange(Width)&&IsPowerOfTwoInRange(Height);

    private static bool IsPowerOfTwoInRange(int Value)=>Value>=MinimumCardTexels&&Value<=PageTexels&&(Value&(Value-1))==0;

    /// <summary>幅 <paramref name="Width"/> × 高さ <paramref name="Height"/> のカード用の領域を探す。アトラスが満杯なら false。</summary>
    public bool TryAllocate(int Width,int Height,out int X,out int Y){
        if(!IsValidSize(Width,Height)){
            throw new ArgumentOutOfRangeException(nameof(Width),"Card sides must be powers of two within a page.");
        }
        X=0;
        Y=0;
        var Key=(Width,Height);
        if(!this.OpenPages.TryGetValue(Key,out var Open)){
            Open=[];
            this.OpenPages[Key]=Open;
        }
        if(Open.Count==0){
            if(this.FreePages.Count==0){
                return false;
            }
            var Fresh=this.FreePages.Pop();
            this.PageClass[Fresh]=Key;
            this.PageSlots[Fresh]=new bool[(PageTexels/Width)*(PageTexels/Height)];
            this.PageUsed[Fresh]=0;
            Open.Add(Fresh);
        }
        var Page=Open[^1];
        var Slots=this.PageSlots[Page];
        var Slot=Array.IndexOf(Slots,false);
        Slots[Slot]=true;
        this.PageUsed[Page]++;
        if(this.PageUsed[Page]==Slots.Length){
            Open.RemoveAt(Open.Count-1);
        }
        var Columns=PageTexels/Width;
        X=Page%this.PagesPerSide*PageTexels+Slot%Columns*Width;
        Y=Page/this.PagesPerSide*PageTexels+Slot/Columns*Height;
        return true;
    }

    /// <summary><see cref="TryAllocate"/> が割り当てたカードを解放する。</summary>
    public void Free(int X,int Y,int Width,int Height){
        var Page=Y/PageTexels*this.PagesPerSide+X/PageTexels;
        if(this.PageSlots[Page] is not{}Slots||this.PageClass[Page]!=(Width,Height)){
            throw new InvalidOperationException("The card was not allocated with this size.");
        }
        var Columns=PageTexels/Width;
        var Slot=(Y%PageTexels)/Height*Columns+(X%PageTexels)/Width;
        if(!Slots[Slot]){
            throw new InvalidOperationException("The card was already free.");
        }
        var WasFull=this.PageUsed[Page]==Slots.Length;
        Slots[Slot]=false;
        this.PageUsed[Page]--;
        var Open=this.OpenPages[(Width,Height)];
        if(this.PageUsed[Page]==0){
            Open.Remove(Page);
            this.PageSlots[Page]=null!;
            this.FreePages.Push(Page);
        }else if(WasFull){
            Open.Add(Page);
        }
    }
}

/// <summary>光線が当たった所の近くの物を探す格子。</summary>
public static class LumenObjectGrid{
    /// <summary>
    /// 物の箱から、どれだけ離れたマスまで入れるか（m）。Lumen.hlsl の TraceSurface は、グローバル距離場で見つけた点から
    /// 1.5 ボクセル（少なくとも 0.3 m）以内の物を探す。<paramref name="Reach"/> は、カメラから箱のいちばん遠い所までの、軸ごとの長さ。
    /// </summary>
    public static float Margin(in GlobalDistanceFieldSettings Field,Vector3 Reach){
        var Voxel=Field.VoxelSizeMeters;
        var Far=MathF.Max(Reach.X,MathF.Max(Reach.Y,Reach.Z));
        for(var Level=1;Level<Field.ClipmapCount&&Far>Voxel*(Field.Resolution/2-2);Level++){
            Voxel*=2f;
        }
        return MathF.Max(0.3f,Voxel*1.5f);
    }
    /// <summary>
    /// 世界の軸に沿った箱までの距離（軸ごとの最大）を、物自身の軸で測った距離（同じく最大）で割った比の上限。軸がそろった物は 1、
    /// 斜めの物は最大で √3。Lumen.hlsl の FindObject は、世界の箱までの距離がこの比の分だけ離れた物を、細かく調べずに除く。
    /// </summary>
    public static float BoxReach(in Matrix4x4 LocalToWorld,in Matrix4x4 WorldToLocal){
        var X=new Vector3(WorldToLocal.M11,WorldToLocal.M21,WorldToLocal.M31).Length()*Vector3.Abs(new Vector3(LocalToWorld.M11,LocalToWorld.M12,LocalToWorld.M13));
        var Y=new Vector3(WorldToLocal.M12,WorldToLocal.M22,WorldToLocal.M32).Length()*Vector3.Abs(new Vector3(LocalToWorld.M21,LocalToWorld.M22,LocalToWorld.M23));
        var Z=new Vector3(WorldToLocal.M13,WorldToLocal.M23,WorldToLocal.M33).Length()*Vector3.Abs(new Vector3(LocalToWorld.M31,LocalToWorld.M32,LocalToWorld.M33));
        var Sum=X+Y+Z;
        return MathF.Max(Sum.X,MathF.Max(Sum.Y,Sum.Z));
    }
}

/// <summary>カードの細かさの見積もり。<see cref="Fit"/> は細かさに掛ける割合、<see cref="MaximumDistance"/> より遠い物にはカードを割り当てない。</summary>
public readonly record struct LumenCardPlan(float Fit,float MaximumDistance){
    public static LumenCardPlan Full=>new(1f,float.PositiveInfinity);
}

/// <summary>
/// アトラスに入るカードの細かさを決める。光線が当たった面にカードが無いと、そこで跳ね返る光が分からない。そこで、細かさを落としてでも
/// 全部の物を入れ、それでも足りないときだけ遠い物から外す。
/// </summary>
public static class LumenCardBudget{
    /// <summary>この距離より遠い物は、距離に反比例して粗くする。</summary>
    public const float FullDensityDistanceMeters=25f;
    private const float MinimumFit=1f/64f;
    /// <summary>新しく決めるときに使うページの割合。物が少し増えても、すぐには決め直さなくて済む。</summary>
    private const float TargetUsage=0.85f;
    /// <summary>細かさを上げ直してよい、上げた後のページの割合。</summary>
    private const float RaiseUsage=0.7f;

    public static float Density(float TexelsPerMeter,float DistanceMeters)=>TexelsPerMeter*MathF.Min(1f,FullDensityDistanceMeters/MathF.Max(DistanceMeters,1e-3f));

    /// <summary><paramref name="Current"/> のままで入るなら、それを返す。<paramref name="Objects"/> は、近い順に並べ替える。</summary>
    public static LumenCardPlan Plan(Span<(float Distance,Vector3 Size)>Objects,float TexelsPerMeter,int MaximumTexels,int PageCount,LumenCardPlan Current){
        var Pages=Count(Objects,Current.Fit,TexelsPerMeter,MaximumTexels,PageCount,out _);
        if(Pages<=PageCount&&float.IsPositiveInfinity(Current.MaximumDistance)
            &&(Current.Fit>=1f||Count(Objects,Current.Fit*2f,TexelsPerMeter,MaximumTexels,PageCount,out _)>PageCount*RaiseUsage)){
            return Current;
        }
        for(var Fit=1f;Fit>=MinimumFit;Fit*=0.5f){
            if(Count(Objects,Fit,TexelsPerMeter,MaximumTexels,PageCount,out _)<=PageCount*TargetUsage){
                return new LumenCardPlan(Fit,float.PositiveInfinity);
            }
        }
        // いちばん粗くしても入らない。近い物から、入るだけ入れる。
        Objects.Sort(static (A,B)=>A.Distance.CompareTo(B.Distance));
        _=Count(Objects,MinimumFit,TexelsPerMeter,MaximumTexels,(int)(PageCount*TargetUsage),out var Fitting);
        if(Current.Fit==MinimumFit&&Fitting>0&&Fitting<Objects.Length&&float.IsFinite(Current.MaximumDistance)){
            // 目が少し動くたびに入れ替えないよう、境の差が小さいうちは前の境を使う。
            var Limit=Objects[Fitting-1].Distance;
            if(MathF.Abs(Limit-Current.MaximumDistance)<=Current.MaximumDistance*0.1f){
                return Current;
            }
        }
        var Reach=0f;
        if(Fitting>0){
            Reach=Objects[Fitting-1].Distance;
        }
        return new LumenCardPlan(MinimumFit,Reach);
    }

    /// <summary>必要なページの数。<paramref name="Limit"/> を超えた所で数えるのをやめる。<paramref name="Fitting"/> は、入った物の数。</summary>
    private static int Count(ReadOnlySpan<(float Distance,Vector3 Size)>Objects,float Fit,float TexelsPerMeter,int MaximumTexels,int Limit,out int Fitting){
        // 辺の長さは 8〜128 の 5 通りなので、大きさの組は 25 通り。
        Span<int>Free=stackalloc int[25];
        Free.Clear();
        var Pages=0;
        for(Fitting=0;Fitting<Objects.Length;Fitting++){
            var (Distance,Size)=Objects[Fitting];
            var Density=LumenCardBudget.Density(TexelsPerMeter,Distance)*Fit;
            for(var Face=0;Face<LumenCards.FaceCount;Face++){
                var (Width,Height)=LumenCards.Resolution(Face,Size,Density,MaximumTexels);
                ref var Slots=ref Free[(BitOperations.Log2((uint)Width)-3)*5+BitOperations.Log2((uint)Height)-3];
                if(Slots==0){
                    Pages++;
                    Slots=(LumenCardAtlas.PageTexels/Width)*(LumenCardAtlas.PageTexels/Height);
                }
                Slots--;
            }
            if(Pages>Limit){
                return Pages;
            }
        }
        return Pages;
    }
}

/// <summary>
/// サーフェスキャッシュのカード形状（ADR-0078/M0111）。各メッシュには自身の空間にあるボックスの 6 面それぞれに 1 つ、計 6 枚のカードを割り当てる。面 f のカードは
/// <see cref="Axis"/>(f) 側からボックスを見る。(<see cref="U"/>、<see cref="V"/>) はボックス面に広がり、U x V = Axis となる。メッシュ
/// 空間の点 q は、ボックス中心 c、U、V、Axis 方向の半サイズ hu、hv、hn を使って、クリップ座標 x = (q - c)·U / hu、y = (q - c)·V / hv、深度 z =
/// (hn - (q - c)·Axis) / 2hn に写像する。Lumen.hlsl の CardCoordinates と CardPoint も同じ写像を使い、キャプチャーには
/// <see cref="CaptureProjection"/> を使う。
/// </summary>
public static class LumenCards{
    public const int FaceCount=6;
    private static readonly Vector3[]Axes=[Vector3.UnitX,-Vector3.UnitX,Vector3.UnitY,-Vector3.UnitY,Vector3.UnitZ,-Vector3.UnitZ];
    private static readonly Vector3[]Us=[-Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitX,Vector3.UnitX,Vector3.UnitX,-Vector3.UnitX];
    private static readonly Vector3[]Vs=[Vector3.UnitY,Vector3.UnitY,-Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitY,Vector3.UnitY];

    public static Vector3 Axis(int Face)=>Axes[Face];
    public static Vector3 U(int Face)=>Us[Face];
    public static Vector3 V(int Face)=>Vs[Face];

    /// <summary>カードが囲むボックス。メッシュの境界を、サイズの 1% および各面につき 1 mm ずつ拡張する。境界面と完全に一致する面も、キャプチャーの深度範囲でクリップされない。平坦な軸にも厚みを持たせる。</summary>
    public static (Vector3 Minimum,Vector3 Maximum)CardBox(Vector3 BoundsMinimum,Vector3 BoundsMaximum){
        var Margin=(BoundsMaximum-BoundsMinimum)*0.01f+new Vector3(0.001f);
        return (BoundsMinimum-Margin,BoundsMaximum+Margin);
    }

    /// <summary>キャプチャー用のビュープロジェクション（Stage プログラムの乗算と同じ行ベクトル規約）。メッシュ空間からカードのクリップ空間へ変換する。</summary>
    public static Matrix4x4 CaptureProjection(int Face,Vector3 BoxMinimum,Vector3 BoxMaximum){
        var Centre=(BoxMinimum+BoxMaximum)*0.5f;
        var Half=Vector3.Max((BoxMaximum-BoxMinimum)*0.5f,new Vector3(1e-5f));
        var AxisU=Us[Face];
        var AxisV=Vs[Face];
        var AxisN=Axes[Face];
        var Hu=Vector3.Dot(Vector3.Abs(AxisU),Half);
        var Hv=Vector3.Dot(Vector3.Abs(AxisV),Half);
        var Hn=Vector3.Dot(Vector3.Abs(AxisN),Half);
        return new Matrix4x4(
            AxisU.X/Hu,AxisV.X/Hv,-AxisN.X/(2f*Hn),0f,
            AxisU.Y/Hu,AxisV.Y/Hv,-AxisN.Y/(2f*Hn),0f,
            AxisU.Z/Hu,AxisV.Z/Hv,-AxisN.Z/(2f*Hn),0f,
            -Vector3.Dot(Centre,AxisU)/Hu,-Vector3.Dot(Centre,AxisV)/Hv,(Hn+Vector3.Dot(Centre,AxisN))/(2f*Hn),1f);
    }

    /// <summary>
    /// カードのテクセル密度。<paramref name="TexelsPerMeter"/> と各軸のワールド長の積より大きい、最も近い 2 の累乗を選び、
    /// <see cref="LumenCardAtlas.MinimumCardTexels"/> から <paramref name="MaximumTexels"/> の範囲に収める。
    /// <paramref name="Size"/> は、オブジェクトのスケールを掛けた、箱の各ローカル軸の長さ（m）。
    /// </summary>
    public static (int Width,int Height)Resolution(int Face,Vector3 Size,float TexelsPerMeter,int MaximumTexels){
        var WorldU=Vector3.Dot(Vector3.Abs(Us[Face]),Size);
        var WorldV=Vector3.Dot(Vector3.Abs(Vs[Face]),Size);
        return (Side(WorldU*TexelsPerMeter,MaximumTexels),Side(WorldV*TexelsPerMeter,MaximumTexels));

        static int Side(float Texels,int Maximum){
            if(!float.IsFinite(Texels)||Texels<=LumenCardAtlas.MinimumCardTexels){
                return LumenCardAtlas.MinimumCardTexels;
            }
            var Rounded=(int)BitOperations.RoundUpToPowerOf2((uint)Math.Min(MathF.Ceiling(Texels),Maximum));
            return Math.Clamp(Rounded,LumenCardAtlas.MinimumCardTexels,Maximum);
        }
    }
}
