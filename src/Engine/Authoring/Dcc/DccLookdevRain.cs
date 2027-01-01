namespace AIGameEngine.Authoring.Dcc;

/// <summary>雨の効果の C#。標準の部品に雨がないので、ゲームの Source に 1 つだけ書き出し、どの天候の設定からも使う。</summary>
internal static class DccLookdevRain{
    internal const string Type="LookdevRain";
    internal const string FileName="Source/Effects/LookdevRain.cs";

    internal const string Code="""
        using System.Numerics;
        using AIGameEngine.Effects;
        using AIGameEngine.Entities;
        using AIGameEngine.Numerics;
        using AIGameEngine.Runtime.Lighting;
        using AIGameEngine.Runtime.Windows;

        /// <summary>カメラの周りに降る雨。シーンに 1 つ置く。屋根の下でも降るので、屋内では Count を 0 にする。</summary>
        [Effect(Capacity=12000)]
        public struct LookdevRain(){
            /// <summary>雨粒の数。</summary>
            public int Count=6000;
            /// <summary>落ちる速さ（m/s）。</summary>
            public float Speed=9f;
            /// <summary>風に流される速さ（m/s）。+R の向き。</summary>
            public float Wind=1.2f;
            /// <summary>降らせる範囲の、横と高さ（m）。カメラが真ん中になる。</summary>
            public float Width=24f;
            public float Height=14f;
            /// <summary>雨粒の明るさ。1 で、画面の白と同じくらいになる。</summary>
            public float Brightness=0.5f;
            /// <summary>画面の白の明るさ（nit）。シーンの露出から決まる。</summary>
            public float White=1f;
            public struct Particle{
                public Vector3 Position;
                public float Pace;
                public float Age;
                public float Life;
            }

            [EffectBirth(Count=nameof(Count))]
            public static void Spawn(ref Particle Particle,in LookdevRain Self,in EffectFrame Frame,ref EffectRandom Random){
                var Place=Random.InBox()*0.5f;
                Particle.Position=Frame.Origin+new Vector3(Place.X*Self.Width,Place.Y*Self.Height,Place.Z*Self.Width);
                Particle.Pace=Random.Range(0.8f,1.2f);
                // 雨粒は消さずに、範囲の中で使い回す。
                Particle.Life=1e9f;
            }
            public static void Move(ref Particle Particle,in LookdevRain Self,in EffectFrame Frame){
                // 範囲の外へ出た粒は、反対側から入れ直す。カメラが動いても、いつも周りに降る。
                var Away=Particle.Position+new Vector3(Self.Wind,-Self.Speed*Particle.Pace,0f)*Frame.Step-Frame.Origin;
                Away.X-=Self.Width*MathF.Floor(Away.X/Self.Width+0.5f);
                Away.Y-=Self.Height*MathF.Floor(Away.Y/Self.Height+0.5f);
                Away.Z-=Self.Width*MathF.Floor(Away.Z/Self.Width+0.5f);
                Particle.Position=Frame.Origin+Away;
            }
            [EffectDraw(Look=EffectLook.Glow)]
            public static EffectSprite Draw(in Particle Particle,in LookdevRain Self)=>
                new(Particle.Position,0.018f,new Vector3(0.75f,0.85f,1f)*(Self.Brightness*Self.White)){Stretch=new Vector3(Self.Wind,-Self.Speed*Particle.Pace,0f)*0.045f};
        }
        /// <summary>雨をカメラの周りへ運ぶ。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        [RunsAfter(typeof(CameraOriginSync))]
        public struct LookdevRainFollow:ISystem{
            private Logical.Vector3 Eye;
            private float White;
            public void Update(in PostProcessVolume Post){
                this.White=MathF.Pow(2f,(Post.MinEv100+MathF.Max(Post.MinEv100,Post.MaxEv100))*0.5f-Post.ExposureCompensation)*1.2f;
                if(Post.ExposureMethod==ExposureMethod.Manual){this.White=MathF.Pow(2f,Post.MinEv100-Post.ExposureCompensation)*1.2f;}
                if(Post.ExposureMethod==ExposureMethod.Legacy){this.White=0f;}
            }
            public void Update(Entity Entity,in Transform Transform,in Camera Camera,in State State){
                if(Camera.Active&&RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)==FixedTransformResolveStatus.Success){this.Eye=new(World.M41,World.M42,World.M43);}
            }
            public void Update(ref Transform Transform,ref LookdevRain Rain,in State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime){return;}
                Transform.Position=this.Eye;
                if(this.White>0f){Rain.White=this.White;}
            }
        }

        """;
}
