using System.Buffers.Binary;
using System.Numerics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>1 本の場所。森の物から見た位置（X=右、Y=上、Z=奥）。</summary>
public readonly record struct DccFoliageSpot(Vector3 Place,float Turn,float Scale);

/// <param name="Skipped">植えなかった数と理由。</param>
/// <param name="HasGround">地面に合わせたか。</param>
public sealed record DccFoliageScatterResult(IReadOnlyList<DccFoliageSpot> Spots,IReadOnlyList<string> Skipped,bool HasGround);

/// <summary>植物を散らす場所を決める。同じ条件なら、いつも同じ並びになる。</summary>
public static class DccFoliageScatter{
    public const int MostSpots=4000;
    /// <summary>キャラクターのすぐそばには植えない。</summary>
    private const float ClearMeters=1.5f;

    /// <param name="World">森の物の、シーンの中の場所と向き。</param>
    /// <param name="Scene">地面を調べるシーン。null なら、平らな所に並べる。</param>
    public static DccFoliageScatterResult Scatter(DccFoliageRecipe Recipe,Matrix4x4 World,DccSceneSolids? Scene){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(!Matrix4x4.Invert(World,out var Inverse)){throw new InvalidOperationException(T("置く物の大きさが 0 です。","The size of the object to place is 0.","El tamaño del objeto a colocar es 0.","要放置的物体大小为 0。","배치할 물체의 크기가 0입니다."));}
        var Area=Math.Max(Recipe.AreaMeters,0f);
        var Spacing=Math.Max(Recipe.SpacingMeters,0.1f);
        var Side=Math.Max(1,(int)MathF.Floor(Area/Spacing+0.001f));
        if((long)Side*Side>MostSpots*4L){throw new InvalidOperationException(T($"{Area:0}m 四方に {Spacing:0.0}m おきでは多すぎます。間を広げるか、広さを減らしてください。",$"Too many for a {Area:0}m square at {Spacing:0.0}m spacing. Widen the spacing or reduce the area.",$"Demasiados para {Area:0} m de lado cada {Spacing:0.0} m. Aumenta la separación o reduce el área.",$"在 {Area:0}m 见方内按 {Spacing:0.0}m 间隔放置过多。请加大间距或缩小面积。",$"{Area:0}m 사방에 {Spacing:0.0}m 간격으로는 너무 많습니다. 간격을 넓히거나 넓이를 줄이세요."));}
        var HasGround=Scene?.Corners.Count>0;
        var Random=new DccRandom(Recipe.Seed,4211u);
        var Spots=new List<DccFoliageSpot>();
        var (Off,Steep,Covered,Close)=(0,0,0,0);
        var Flat=MathF.Cos(Math.Clamp(Recipe.MaxSlopeDegrees,0f,90f)*MathF.PI/180f);
        for(var Row=0;Row<Side;Row++){
            for(var Column=0;Column<Side;Column++){
                // どの場所でも同じ数だけ乱数を使い、1 か所の違いがほかの並びを変えないようにする。
                var Chance=(float)Random.NextUnit();
                var ShiftX=((float)Random.NextUnit()-0.5f)*0.7f;
                var ShiftZ=((float)Random.NextUnit()-0.5f)*0.7f;
                var Turn=(float)Random.NextUnit()*MathF.Tau;
                var Scale=1f+((float)Random.NextUnit()*2f-1f)*Math.Clamp(Recipe.SizeVariation,0f,0.9f);
                var Local=new Vector3((Column+0.5f+ShiftX-Side*0.5f)*Spacing,0f,(Row+0.5f+ShiftZ-Side*0.5f)*Spacing);
                if(Side==1){Local=Vector3.Zero;}
                else if(Chance>=Recipe.Density){continue;}
                if(HasGround){
                    var Place=Vector3.Transform(Local,World);
                    if(!Scene!.TryGround(Place.X,Place.Z,out var Height,out var Normal,out var IsCovered)){
                        Off++;
                        continue;
                    }
                    if(Normal.Y<Flat){
                        Steep++;
                        continue;
                    }
                    if(IsCovered){
                        Covered++;
                        continue;
                    }
                    if(Scene.Points.Any(Point=>Point.Kind!=DccScenePointKind.Thing&&new Vector2(Point.Place.X-Place.X,Point.Place.Z-Place.Z).Length()<ClearMeters)){
                        Close++;
                        continue;
                    }
                    Local=Vector3.Transform(Place with{Y=Height},Inverse);
                }
                if(Spots.Count>=MostSpots){throw new InvalidOperationException(T($"1 つの森は {MostSpots} 本までです。間を広げるか、広さを減らしてください。",$"A forest can have at most {MostSpots} trees. Widen the spacing or reduce the area.",$"Un bosque admite como máximo {MostSpots} árboles. Aumenta la separación o reduce el área.",$"一片森林最多 {MostSpots} 棵。请加大间距或缩小面积。",$"숲 하나는 최대 {MostSpots}그루입니다. 간격을 넓히거나 넓이를 줄이세요."));}
                Spots.Add(new(Local,Turn,Scale));
            }
        }
        var Skipped=new List<string>();
        void Count(int Number,string Why){if(Number>0){Skipped.Add(T($"{Why} {Number} か所",$"{Why}: {Number} spots",$"{Why}: {Number} puntos",$"{Why} {Number} 处",$"{Why} {Number}곳"));}}
        Count(Off,T("地面のない","without ground","sin suelo","无地面的","지면 없는"));
        Count(Steep,T("急な坂の","on steep slopes","en pendientes pronunciadas","陡坡的","가파른 경사의"));
        Count(Covered,T("岩や建物の","on rocks or buildings","sobre rocas o edificios","岩石或建筑的","바위나 건물의"));
        Count(Close,T("キャラクターのすぐそばの","right next to characters","junto a personajes","紧邻角色的","캐릭터 바로 옆의"));
        return new(Spots,Skipped,HasGround);
    }

    /// <summary>標準の並べる部品（PlacedMeshes）が読む形にする。</summary>
    public static byte[] ToPlacements(IReadOnlyList<DccFoliageSpot> Spots){
        ArgumentNullException.ThrowIfNull(Spots);
        var Bytes=new byte[Spots.Count*40];
        var At=0;
        foreach(var Spot in Spots){
            var (Sin,Cos)=MathF.SinCos(Spot.Turn*0.5f);
            foreach(var Value in new[]{Spot.Place.X,Spot.Place.Y,Spot.Place.Z,0f,Sin,0f,Cos,Spot.Scale,Spot.Scale,Spot.Scale}){
                BinaryPrimitives.WriteSingleLittleEndian(Bytes.AsSpan(At),Value);
                At+=4;
            }
        }
        return Bytes;
    }
}
