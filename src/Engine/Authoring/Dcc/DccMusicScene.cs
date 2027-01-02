using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>曲と、場面で変わる曲をシーンに置く。鳴らすのは標準の <c>AudioSource</c> で、切り替えと、耳に付いて動く処理は書き出した C# が受け持つ。</summary>
public static class DccMusicScene{
    public const string SourcePath="Source/Audio/GameMusic.cs";
    private const string SourceType="AIGameEngine.Runtime.Windows.AudioSource";

    public static string NodeName(string Name)=>ToolNames.Music.With(Name);
    public static string ReverbName(string Name)=>ToolNames.Reverb.With(Name);

    /// <summary>1 つの曲を、どこにいても同じ大きさで繰り返し鳴らす。</summary>
    public static (string Text,string Id) Place(Document Doc,string Title,string WavPath)=>SceneEditing.MergeNode(Doc,new(NodeName(Title),[
        SceneEditing.TransformComponent(0,0,0),
        Source(WavPath,null,null),
        SceneEditing.GeneratedComponent("GameMusic.FollowEar",new())
    ],[]));

    /// <summary>場面で変わる曲と、響く場所を置く。</summary>
    public static (string Text,string Id) Place(Document Doc,DccAdaptiveAudioRecipe Recipe,IReadOnlyList<string> WavPaths){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(WavPaths);
        float? Farthest=null;
        if(!Recipe.HeardEverywhere){Farthest=Math.Max(1.5f,Recipe.MaxAudibleDistanceMeters);}
        var Mood=Recipe.State switch{DccMusicCombatState.Combat=>"Battle",DccMusicCombatState.BossPinch=>"Pinch",_=>"Explore"};
        var (Seconds,Amount,Damping)=DccAdaptiveAudioEngine.ReverbOf(Recipe);
        var Size=Math.Clamp(Recipe.ReverbSizeMeters,2f,1000f);
        var Echoing=SceneEditing.MergeNode(Doc,new(ReverbName(Recipe.Name),[
            SceneEditing.TransformComponent(0,0,0),
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.ReverbZone",new(){
                ["Width"]=Size,["Height"]=Size,["Length"]=Size,["Seconds"]=Seconds,["Amount"]=Amount,["Damping"]=Damping})
        ],[]));
        List<JsonObject> Parts=[
            SceneEditing.TransformComponent(0,0,0),
            SceneEditing.GeneratedComponent("GameMusic.AdaptiveMusic",new(){["Mood"]=Mood,["Intensity"]=Math.Clamp(Recipe.CombatIntensity,0f,1f)})
        ];
        IReadOnlyList<string> Withdrawn=[];
        if(Recipe.HeardEverywhere){Parts.Add(SceneEditing.GeneratedComponent("GameMusic.FollowEar",new()));}
        else{Withdrawn=["GameMusic.FollowEar"];}
        return SceneEditing.MergeNode(Doc with{Text=Echoing.Text},new(NodeName(Recipe.Name),Parts,[
            Layer(ToolNames.BaseLayer.Text,"Explore",WavPaths[0],Starts("Explore")),
            Layer(ToolNames.CombatLayer.Text,"Battle",WavPaths[1],Starts("Battle")),
            Layer(ToolNames.DangerLayer.Text,"Pinch",WavPaths[2],Starts("Pinch"))
        ]),WithdrawnTypes:Withdrawn);

        decimal Starts(string From){
            if(From=="Explore"){return 1m;}
            if(From=="Battle"&&Mood!="Explore"){return (decimal)Math.Clamp(Recipe.CombatIntensity,0f,1f);}
            return From=="Pinch"&&Mood=="Pinch"?1m:0m;
        }
        SceneGeneratedNode Layer(string Name,string From,string Wav,decimal Volume)=>new(Name,[
            SceneEditing.TransformComponent(0,0,0),
            Source(Wav,Volume,Farthest),
            SceneEditing.GeneratedComponent("GameMusic.MusicLayer",new(){["From"]=From})
        ],[]);
    }

    private static JsonObject Source(string WavPath,decimal? Volume,float? Farthest){
        var Members=new JsonObject{["Sound"]=WavPath,["Loop"]=true,["Playing"]=true,["MinimumDistance"]=1,["MaximumDistance"]=Farthest??100f};
        if(Volume!=null){Members["Volume"]=Volume;}
        return SceneEditing.GeneratedComponent(SourceType,Members);
    }

    /// <summary>どの曲でも同じ中身の、切り替えの C#。</summary>
    public static string SourceCode()=>"""
        using AIGameEngine.Entities;
        using AIGameEngine.Runtime.Windows;
        namespace GameMusic;

        /// <summary>曲の場面。後ろの物ほど、重なる音が増える。</summary>
        public enum MusicMood{Explore,Battle,Pinch}

        /// <summary>
        /// 場面で変わる曲。ゲームの System から、次の 1 行で切り替える。
        /// <code>public void Update(ref AdaptiveMusic Music){ Music.Mood=MusicMood.Battle; }</code>
        /// </summary>
        public struct AdaptiveMusic(){
            public MusicMood Mood=MusicMood.Explore;
            /// <summary>戦闘の音の大きさ（0～1）。</summary>
            public float Intensity=0.65f;
            /// <summary>曲全体の大きさ（0～1）。</summary>
            public float Volume=1f;
            /// <summary>切り替わるまでの時間（秒）。</summary>
            public float FadeSeconds=1.5f;
        }

        /// <summary><see cref="AdaptiveMusic"/> の子に付ける。<see cref="From"/> の場面から、後ろの場面まで鳴る。</summary>
        public struct MusicLayer(){
            public MusicMood From=MusicMood.Explore;
        }

        /// <summary>聞き手（AudioListener）の場所へ付いて動く。どこにいても同じ大きさで、左右に寄らずに聞こえる。</summary>
        public struct FollowEar;

        /// <summary>場面に合わせて、重ねた音の大きさをなめらかに変える。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        [RunsBefore(typeof(AudioSourceSync))]
        internal struct AdaptiveMusicMix:ISystem{
            public void Update(ref AudioSource Source,in MusicLayer Layer,in Parent<AdaptiveMusic> Music,ref State State){
                var Target=0f;
                if(Music.Value.Mood>=Layer.From){Target=Math.Clamp(Music.Value.Volume,0f,1f);}
                if(Layer.From==MusicMood.Battle){Target*=Math.Clamp(Music.Value.Intensity,0f,1f);}
                var Step=Math.Clamp(State.FrameDeltaSeconds/Math.Max(0.01f,Music.Value.FadeSeconds),0f,1f);
                Source.Volume+=Math.Clamp(Target-Source.Volume,-Step,Step);
            }
        }

        /// <summary>この順に動く。耳の場所を読んでから、音を移す。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        [RunsAfter(typeof(AudioListenerSync))]
        [RunsBefore(typeof(AudioSourceSync))]
        internal struct FollowEarMove:ISystem{
            private bool Found;
            private Transform Ear;
            public void Update(Entity Entity,in AudioListener Listener,in Transform Place,ref State State){
                this.Found=WorldTransform.TryResolveWorld(Entity,State.World,out var World)==FixedTransformResolveStatus.Success;
                if(!this.Found){return;}
                this.Ear=Place;
                this.Ear.Position=new(World.M41,World.M42,World.M43);
            }
            public void Update(in FollowEar Mark,ref Transform Place){
                if(!this.Found){return;}
                Place.Frame=this.Ear.Frame;
                Place.Position=this.Ear.Position;
            }
        }
        """+"\n";
}
