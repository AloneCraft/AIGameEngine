using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests {
    internal sealed partial class Stage {
        /// <summary>場面の形を置く。置いたスレッドの、次の <see cref="Frame"/> から使う。</summary>
        internal static void Surround(Around?Around)=>Around.Current=Around;
        internal Entity Add(in Transform Transform,in Rubble Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in Leaves Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in Spray Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in Comet Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in Block Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in Rail Effect)=>this.World.Create(Transform,Effect);
    }
    /// <summary>場面を読む効果を置けるようにする。</summary>
    [SystemPhase(SystemPhase.FixedSimulation)]
    internal struct SceneryKinds:IWorldSystem {
        public void Update(in State State){ }
        public void Spawn(ref Transform Transform,ref Rubble Effect){ }
        public void Spawn(ref Transform Transform,ref Leaves Effect){ }
        public void Spawn(ref Transform Transform,ref Spray Effect){ }
        public void Spawn(ref Transform Transform,ref Comet Effect){ }
        public void Spawn(ref Transform Transform,ref Block Effect){ }
        public void Spawn(ref Transform Transform,ref Rail Effect){ }
    }
    /// <summary>試験での場面の形。置く形と地面を、試験が直接決める。</summary>
    internal sealed class Around:IEffectSurroundings {
        [ThreadStatic]internal static Around?Current;
        /// <summary>場面の原点から測った形。</summary>
        internal List<EffectPiece>Pieces { get; }=[];
        internal Func<Logical.Vector3,float>?Ground { get; init; }
        internal EffectTriangles?Mesh { get; init; }
        internal List<EffectWind>Winds { get; }=[];
        internal List<EffectWater>Waters { get; }=[];
        public int GroundVersion=>Convert.ToInt32(this.Ground is not null);
        public void Collect(Entity Self,Logical.Vector3 Anchor,Logical.Vector3 From,Logical.Vector3 To,List<EffectPiece>Pieces){
            Assert.True((-Anchor).TryToSingle(out var Away));
            Assert.True((From-Anchor).TryToSingle(out var Low));
            Assert.True((To-Anchor).TryToSingle(out var High));
            foreach(var Piece in this.Pieces){
                var Moved=Piece with{ A=Piece.A+Away };
                if(Piece.Kind==SceneShapes.Triangle){ Moved=Moved with{ B=Piece.B+Away,C=Piece.C+Away }; }
                var (Near,Far)=Moved.Bounds();
                if(Near.X<=High.X&&Near.Y<=High.Y&&Near.Z<=High.Z&&Far.X>=Low.X&&Far.Y>=Low.Y&&Far.Z>=Low.Z){ Pieces.Add(Moved); }
            }
        }
        public bool TryGround(Logical.Vector3 Place,out LogicalScalar Height){
            Height=default;
            if(this.Ground is null){ return false; }
            Height=LogicalScalar.FromSingle(this.Ground(Place));
            return true;
        }
        public bool TryMesh(Entity Entity,Logical.Vector3 Anchor,out EffectTriangles Mesh){
            Mesh=this.Mesh??default;
            return this.Mesh is not null;
        }
        public bool TryShape(string AssetPath,out System.Numerics.Vector3[]Positions,out int[]Indices){
            (Positions,Indices)=([],[]);
            return false;
        }
    }
}

namespace CSharpGameEngine.Effects.Tests {
    [SystemPhase(SystemPhase.PostPhysics)]
    [RunsAfter(typeof(EffectSceneBegin))]
    [RunsBefore(typeof(EffectSceneReady))]
    internal struct AroundSceneBegin:IWorldSystem {
        public void Update(EffectServer Effects,in State State){
            var Around=Tests.Around.Current;
            Effects.Scene.SetSurroundings(Around);
            if(Around is null){ return; }
            foreach(var Wind in Around.Winds){ Effects.Scene.Add(Wind); }
            foreach(var Water in Around.Waters){ Effects.Scene.Add(Water); }
        }
    }
}
