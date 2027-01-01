using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="Collision">見た目と違う当たりの形。null なら見た目の形をそのまま使う。</param>
public sealed record DccScatterModel(IReadOnlyList<DccMeshPart> Parts,IReadOnlyList<DccMeshPart>? Collision);

/// <summary>地形に並べる石柱・木・岩の、初めに置く形。同じ場所に別の GLB を置けば差し替えられる。</summary>
public static class DccScatterModels{
    public const string Folder="Assets/Models/Scatter/";

    public static string ModelPath(string AssetName)=>Folder+DccAssetBridge.SanitizeFileStem(AssetName,"scatter")+".glb";
    public static string CollisionPath(string AssetName)=>Folder+DccAssetBridge.SanitizeFileStem(AssetName,"scatter")+"_collision.glb";

    public static bool IsPillar(string AssetName)=>AssetName.Contains("pillar",StringComparison.OrdinalIgnoreCase);
    public static bool IsTree(string AssetName)=>AssetName.Contains("tree",StringComparison.OrdinalIgnoreCase);

    public static DccScatterModel Create(string AssetName){
        ArgumentException.ThrowIfNullOrWhiteSpace(AssetName);
        if(IsPillar(AssetName)){
            return new([new("Stone",Lathe([(0f,-0.1f),(0.42f,-0.1f),(0.42f,0.14f),(0.3f,0.2f),(0.26f,1.36f),(0.38f,1.44f),(0.38f,1.6f),(0f,1.6f)],12),new(0.32f,0.31f,0.30f))],null);
        }
        if(IsTree(AssetName)){
            // 葉の下を歩けるように、当たりは幹だけにする。
            var Trunk=Lathe([(0f,-0.15f),(0.15f,-0.15f),(0.1f,1.3f),(0f,1.3f)],8);
            var Leaves=Lathe([(0f,0.9f),(0.95f,0.9f),(0.45f,1.75f),(0.72f,1.75f),(0.3f,2.5f),(0.48f,2.5f),(0f,3.5f)],9);
            return new([new("Trunk",Trunk,new(0.16f,0.09f,0.05f)),new("Leaves",Leaves,new(0.05f,0.17f,0.06f))],
                [new("Trunk",Lathe([(0f,-0.15f),(0.15f,-0.15f),(0.1f,3f),(0f,3f)],8),new(0.16f,0.09f,0.05f))]);
        }
        return new([new("MossRock",Lathe([(0f,-0.2f),(0.38f,-0.15f),(0.5f,0.15f),(0.36f,0.45f),(0f,0.6f)],7,0.18f),new(0.20f,0.22f,0.17f))],null);
    }

    /// <summary>半径と高さの並びを、縦の軸のまわりに回した閉じた形。面ごとに平らな法線を持つ。</summary>
    /// <param name="Bumpiness">頂点ごとに半径を変える割合。岩のように、いびつにするときに使う。</param>
    private static DccMeshData Lathe((float Radius,float Height)[] Profile,int Sides,float Bumpiness=0f){
        var Rng=new DccRandom(17u,311u);
        var Rings=new Vector3[Profile.Length,Sides];
        for(var Ring=0;Ring<Profile.Length;Ring++){
            for(var Side=0;Side<Sides;Side++){
                var Angle=MathF.Tau*Side/Sides;
                var Radius=Profile[Ring].Radius*(1f+((float)Rng.NextUnit()*2f-1f)*Bumpiness);
                Rings[Ring,Side]=new(MathF.Cos(Angle)*Radius,Profile[Ring].Height,MathF.Sin(Angle)*Radius);
            }
        }
        var Positions=new List<Vector3>();
        var Normals=new List<Vector3>();
        var Uvs=new List<Vector2>();
        void Triangle(Vector3 A,Vector3 B,Vector3 C){
            var Cross=Vector3.Cross(B-A,C-A);
            if(Cross.LengthSquared()<1e-12f){return;}
            foreach(var Point in new[]{A,B,C}){
                Positions.Add(Point);
                Normals.Add(Vector3.Normalize(Cross));
                Uvs.Add(new(Point.X+0.5f,Point.Y));
            }
        }
        for(var Ring=0;Ring<Profile.Length-1;Ring++){
            for(var Side=0;Side<Sides;Side++){
                var Next=(Side+1)%Sides;
                Triangle(Rings[Ring,Side],Rings[Ring+1,Side],Rings[Ring+1,Next]);
                Triangle(Rings[Ring,Side],Rings[Ring+1,Next],Rings[Ring,Next]);
            }
        }
        return new DccMeshData{Positions=[..Positions],Normals=[..Normals],Uvs=[..Uvs],Indices=[..Enumerable.Range(0,Positions.Count)]};
    }
}
