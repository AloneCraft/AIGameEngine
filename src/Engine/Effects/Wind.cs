using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;

namespace AIGameEngine.Effects;

/// <summary>風の吹き方。</summary>
public enum WindShape:byte{
    /// <summary>場面の全部を、物の前（+F）へ吹く。</summary>
    /// <name ja="全域" en="Everywhere" es="En todas partes" zh="全场景" ko="전역"/>
    Everywhere,
    /// <summary>半径の中だけ、物の前（+F）へ吹く。扇風機や通路の風。</summary>
    /// <name ja="範囲内" en="Within radius" es="Dentro del radio" zh="半径内" ko="반경 안"/>
    Within,
    /// <summary>半径の中を、中心から外へ吹く。爆発や着地の風。速さが負なら吸い込む。</summary>
    /// <name ja="放射" en="Burst" es="Estallido" zh="爆发" ko="버스트"/>
    Burst,
    /// <summary>半径の中を、物の上向き（+U）の軸のまわりに回る。つむじ風。</summary>
    /// <name ja="渦" en="Swirl" es="Remolino" zh="旋涡" ko="소용돌이"/>
    Swirl
}

/// <summary>見た目の物に吹く風の源。物理の剛体は押さない。視覚効果の段は、<see cref="Wind"/> で受ける。</summary>
/// <name ja="風の源" en="Wind source" es="Fuente de viento" zh="风源" ko="바람 소스"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,16)]
public struct WindSource(){
    /// <name ja="形状" en="Shape" es="Forma" zh="形状" ko="형태"/>
    public WindShape Shape=WindShape.Everywhere;
    /// <summary>風の速さ（m/s）。</summary>
    /// <name ja="風速" en="Wind speed" es="Velocidad del viento" zh="风速" ko="풍속"/>
    /// <summary xml:lang="en">Wind speed (m/s).</summary>
    /// <summary xml:lang="es">Velocidad del viento (m/s).</summary>
    /// <summary xml:lang="zh">风速（m/s）。</summary>
    /// <summary xml:lang="ko">바람의 속도(m/s).</summary>
    public float Speed=3f;
    /// <summary>届く半径（m）。<see cref="WindShape.Everywhere"/> では使わない。</summary>
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반경"/>
    /// <summary xml:lang="en">Reach radius (m). Not used with <see cref="WindShape.Everywhere"/>.</summary>
    /// <summary xml:lang="es">Radio de alcance (m). No se usa con <see cref="WindShape.Everywhere"/>.</summary>
    /// <summary xml:lang="zh">作用半径（m）。<see cref="WindShape.Everywhere"/> 时不使用。</summary>
    /// <summary xml:lang="ko">닿는 반경(m). <see cref="WindShape.Everywhere"/>에서는 쓰지 않습니다.</summary>
    public float Radius=5f;
    /// <summary>乱れの強さ（速さに対する割合）。</summary>
    /// <name ja="乱れの強さ" en="Gust strength" es="Intensidad de ráfagas" zh="阵风强度" ko="돌풍 세기"/>
    /// <summary xml:lang="en">Strength of turbulence (relative to speed).</summary>
    /// <summary xml:lang="es">Intensidad de la turbulencia (proporción respecto a la velocidad).</summary>
    /// <summary xml:lang="zh">紊乱强度（相对于风速的比例）。</summary>
    /// <summary xml:lang="ko">난류의 세기(속도에 대한 비율).</summary>
    public float Gust=0.4f;
    /// <summary>乱れの大きさ（m）。</summary>
    /// <name ja="乱れの大きさ" en="Gust size" es="Tamaño de ráfagas" zh="阵风尺寸" ko="돌풍 크기"/>
    /// <summary xml:lang="en">Size of turbulence (m).</summary>
    /// <summary xml:lang="es">Tamaño de la turbulencia (m).</summary>
    /// <summary xml:lang="zh">紊乱尺寸（m）。</summary>
    /// <summary xml:lang="ko">난류의 크기(m).</summary>
    public float GustSize=3f;
}

/// <summary>この刻みに吹いている風 1 つ。</summary>
/// <param name="Direction">吹く向き。<see cref="WindShape.Swirl"/> では軸、<see cref="WindShape.Burst"/> では使わない。</param>
public readonly record struct EffectWind(WindShape Shape,Logical.Vector3 Place,Vector3 Direction,float Speed,float Radius,float Gust,float GustSize);

/// <summary>粒の場所に吹いている風。場面の <see cref="WindSource"/> を全部足した物。</summary>
public readonly struct Wind(EffectTable Table):IEffectSource{
    /// <summary>集める風の数。多すぎるときは、置いた物に近い風を残す。</summary>
    private const int Maximum=16;
    private const uint HeaderWords=2u;
    private const uint SourceWords=11u;
    private readonly EffectTable Table=Table;

    public static uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last){
        List<(float Away,EffectWind Wind,Vector3 Place)>Found=[];
        foreach(var Wind in Scene.Winds){
            if(!(Wind.Speed!=0f)||!float.IsFinite(Wind.Speed)||!(Wind.Place-Near.Frame.Anchor).TryToSingle(out var Place)){continue;}
            var Away=0f;
            if(Wind.Shape!=WindShape.Everywhere){
                Away=Vector3.Distance(Place,Near.Frame.Origin)-Wind.Radius;
                if(!(Wind.Radius>0f)||Away>MathF.Max(Near.Reach,0f)){continue;}
            }
            Found.Add((Away,Wind,Place));
        }
        if(Found.Count==0){return [];}
        Found=[..Found.OrderBy(static Item=>Item.Away).Take(Maximum)];
        var Words=new uint[HeaderWords+(uint)Found.Count*SourceWords];
        var Writer=new EffectWriter(Words);
        Writer.Write(Found.Count);
        Writer.Write(Scene.Time);
        foreach(var (_,Wind,Place) in Found){
            Writer.Write((uint)Wind.Shape);
            Writer.Write(Place);
            Writer.Write(Wind.Direction);
            Writer.Write(Wind.Speed);
            Writer.Write(MathF.Max(Wind.Radius,1e-3f));
            Writer.Write(MathF.Max(Wind.Gust,0f));
            Writer.Write(1f/MathF.Max(Wind.GustSize,0.05f));
        }
        return Words;
    }

    /// <summary>空気の速さ（m/s）。風のない所では 0。</summary>
    public readonly Vector3 At(Vector3 Position){
        var Sum=Vector3.Zero;
        if(this.Table.IsEmpty()){return Sum;}
        var Count=this.Table.Word(0u);
        var Time=this.Table.Number(1u);
        for(var Item=0u;Item<Math.Min(Count,(uint)Maximum);Item++){
            var At=HeaderWords+Item*SourceWords;
            var Shape=this.Table.Word(At);
            var Away=Position-this.Table.Vector(At+1u);
            var Direction=this.Table.Vector(At+4u);
            var Speed=this.Table.Number(At+7u);
            if(Shape!=(uint)WindShape.Everywhere){
                // 縁へ向かって、なめらかに弱くなる。
                var Rest=MathF.Max(1f-Away.Length()/this.Table.Number(At+8u),0f);
                Speed*=Rest*Rest*(3f-2f*Rest);
                if(Shape==(uint)WindShape.Burst){Direction=Away*(1f/MathF.Max(Away.Length(),0.0001f));}
                if(Shape==(uint)WindShape.Swirl){
                    var Across=Vector3.Cross(Direction,Away);
                    Direction=Across*(1f/MathF.Max(Across.Length(),0.0001f));
                }
            }
            if(Speed!=0f){
                // 乱れの形は、風に流されて動く。
                var Detail=this.Table.Number(At+10u);
                var Gust=Motion.Flow((Position-this.Table.Vector(At+4u)*(this.Table.Number(At+7u)*Time))*Detail)*this.Table.Number(At+9u);
                Sum+=(Direction+Gust)*Speed;
            }
        }
        return Sum;
    }
}

/// <summary>CPU で動く見た目の物（布や毛）が読む風。粒が受ける <see cref="Wind"/> と同じ計算をする。</summary>
internal static class WindField{
    /// <summary>空気の速さ（m/s、世界の向き）。</summary>
    internal static Vector3 At(EffectScene Scene,Logical.Vector3 Place){
        if(Scene.Winds.Count==0){return Vector3.Zero;}
        return new Wind(new EffectTable(Wind.Gather(Scene,new EffectNear(default,new EffectFrame{Anchor=Place},0f),[]))).At(Vector3.Zero);
    }
}

/// <summary>置いてある風を集める。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
[RunsBefore(typeof(EffectSceneReady))]
public struct WindGather:ISystem{
    public void Update(Entity Entity,in WindSource Source,EffectServer Effects,in State State){
        if(!Effects.TryPose(Entity,State.World,out var Pose)){return;}
        var Direction=Pose.Forward;
        if(Source.Shape==WindShape.Swirl){Direction=Pose.Up;}
        Effects.Scene.Add(new EffectWind(Source.Shape,Pose.Place,Direction,Source.Speed,Source.Radius,Source.Gust,Source.GustSize));
    }
}
