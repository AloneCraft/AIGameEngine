using System.Collections.Immutable;
using System.Text;
using CSharpGameEngine.Kernels;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>
/// <c>[Effect]</c>の付いたstructを、GPUの計算と、ECSの値を計算へ渡すSystemに直す。
/// 作るSystemは、固定ティックごとに値と生まれる数を集める物、出来事1種類ごとに粒を生む物、描くときの値を送る物の3種類。
/// 生成したSystemは手書きのSystemと同じ<see cref="GameSystemAnalyzer"/>で解析し、同じ一覧に加わる。
/// </summary>
internal static class EffectSystemEmitter {
    internal const string AttributeMetadataName="CSharpGameEngine.Effects.EffectAttribute";
    private const string ServerMetadataName="CSharpGameEngine.Effects.EffectServer";
    private const string Effects="global::CSharpGameEngine.Effects.";
    private const string Entities="global::CSharpGameEngine.Entities.";
    private const string SharedHintName="GameSystem.EffectKernels.g.cs";
    /// <summary>HLSL の定数を持つクラス。ビルドの後で <c>cge build-effects</c> が読む。名前の最後の下線の後ろが、翻訳したファイルの名前になる。</summary>
    private const string ShaderHolder="CgeEffectShaders";

    internal sealed class Output(string Name,string Source,ImmutableArray<Diagnostic>Diagnostics,ImmutableArray<GameSystemResult>Systems):IEquatable<Output> {
        internal readonly string Name=Name;
        internal readonly string Source=Source;
        internal readonly ImmutableArray<Diagnostic>Diagnostics=Diagnostics;
        internal readonly ImmutableArray<GameSystemResult>Systems=Systems;
        private readonly string DiagnosticKey=string.Join("|",Diagnostics.Select(static Item=>Item.Id+Item.GetMessage()+Item.Location.SourceSpan));
        public bool Equals(Output?Other)=>Other is not null&&this.Name==Other.Name&&this.Source==Other.Source&&this.DiagnosticKey==Other.DiagnosticKey;
        public override bool Equals(object?Other)=>this.Equals(Other as Output);
        public override int GetHashCode()=>(this.Name.GetHashCode()*397)^this.Source.GetHashCode();
    }

    /// <summary>この翻訳で使う言語。</summary>
    internal static KernelLanguage LanguageOf(Compilation Compilation){
        if(Compilation.GetTypeByMetadataName(GenerationGate.AndroidHostMetadataName) is not null){ return KernelLanguage.Glsl; }
        if(Compilation.GetTypeByMetadataName(GenerationGate.BrowserHostMetadataName) is not null){ return KernelLanguage.Wgsl; }
        return KernelLanguage.Hlsl;
    }

    internal static Output?Transform(GeneratorAttributeSyntaxContext Context,CancellationToken Token){
        var Compilation=Context.SemanticModel.Compilation;
        if(IsMarkedSystemLibrary(Compilation)){ return null; }
        var Options=(CSharpParseOptions)Context.TargetNode.SyntaxTree.Options;
        return TransformSymbol(Compilation,(INamedTypeSymbol)Context.TargetSymbol,Options,Token);
    }

    internal static Output?TransformSymbol(Compilation Compilation,INamedTypeSymbol Effect,CSharpParseOptions?Options,CancellationToken Token){
        // 効果を動かす部品を入れていないプロジェクトでは、何も作らない。
        if(Compilation.GetTypeByMetadataName(ServerMetadataName) is null){ return null; }
        var Name=Effect.ToDisplayString();
        var Result=KernelTranslator.Translate(Compilation,Effect,null,Token);
        var ReportLocation=Effect.Locations.Length>0&&Effect.Locations[0].IsInSource?Effect.Locations[0]:Location.None;
        if(Result.Program is not { } Program){ return new(Name,string.Empty,Result.Diagnostics,[]); }
        if(Program.Particles is not { } Particles||Effect.ContainingType is not null||Effect.IsGenericType){
            return new(Name,string.Empty,[Diagnostic.Create(KernelDiagnostics.StageShape,ReportLocation,Effect.Name,"write it outside other types, and add a public static method with [EffectBirth] that creates particles")],[]);
        }
        var Writer=new Emission(Compilation,Effect,Program,Particles);
        var Source=Writer.Write();
        Options??=Compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions??new CSharpParseOptions(LanguageVersion.Preview);
        var Tree=CSharpSyntaxTree.ParseText(Source,Options,cancellationToken:Token);
        var Extended=Compilation.AddSyntaxTrees(Tree);
        var Prefix=string.Empty;
        if(!Effect.ContainingNamespace.IsGlobalNamespace){ Prefix=Effect.ContainingNamespace.ToDisplayString()+"."; }
        // 作ったソースの中の位置は、エラーの場所として使えない。効果の宣言の位置に置き換える。
        var Systems=Writer.Systems.Select(System=>GameSystemAnalyzer.Analyze(Extended.GetTypeByMetadataName(Prefix+System)!,Extended,Token).At(ReportLocation)).ToImmutableArray();
        return new(Name,Source,[],Systems);
    }

    private static bool IsMarkedSystemLibrary(Compilation Compilation){
        var AttributeType=Compilation.GetTypeByMetadataName(ExternalSystemCollector.SystemAssemblyAttributeMetadataName);
        return AttributeType is not null&&Compilation.Assembly.GetAttributes().Any(Attribute=>
            SymbolEqualityComparer.Default.Equals(Attribute.AttributeClass,AttributeType));
    }

    internal static void Emit(SourceProductionContext Context,Output Output){
        foreach(var Diagnostic in Output.Diagnostics){ Context.ReportDiagnostic(Diagnostic); }
        // 並列にできない理由の知らせ（SYSGEN046）は、作者が直せないので出さない。
        foreach(var Diagnostic in Output.Systems.SelectMany(static System=>System.Diagnostics)){ Context.ReportDiagnostic(Diagnostic); }
        if(Output.Source.Length>0){ Context.AddSource("GameSystem.Effect."+Output.Name+".g.cs",SourceText.From(Output.Source,Encoding.UTF8)); }
    }

    /// <summary>どの効果でも同じ計算。効果が 1 つでもあるときだけ作る。</summary>
    internal static string WriteShared(Compilation Compilation,CancellationToken Token){
        var Language=LanguageOf(Compilation);
        var Kernels=SharedKernels.Translate(Compilation.References,Token);
        var Source=new StringBuilder("// <auto-generated/>\n#nullable enable\nnamespace CSharpGameEngine.Generated;\n");
        if(Language==KernelLanguage.Hlsl){
            Source.Append("internal static partial class ").Append(ShaderHolder).Append(" {\n");
            foreach(var Kernel in Kernels){ AppendShader(Source,"Shared"+Kernel.Name,Kernel.Hlsl); }
            Source.Append("}\n");
        }
        Source.Append("internal static class EffectSharedSet {\n    internal static readonly ").Append(Effects).Append("EffectSharedKernels Kernels=new(\n");
        Source.Append(string.Join(",\n",Kernels.Select(Kernel=>"        "+Kernel.Name+":"+NewKernel(Kernel.Name,Kernel.Hlsl,Language switch{ KernelLanguage.Wgsl=>Kernel.Wgsl,KernelLanguage.Glsl=>Kernel.Glsl,_=>string.Empty })))).Append(");\n}\n");
        return Source.ToString();
    }
    internal static void EmitShared(SourceProductionContext Context,string Source){
        if(Source.Length>0){ Context.AddSource(SharedHintName,SourceText.From(Source,Encoding.UTF8)); }
    }

    private static void AppendShader(StringBuilder Source,string Name,string Hlsl)=>
        Source.Append("    internal const string ").Append(Name).Append('_').Append(KernelKey.Of(Hlsl)).Append('=').Append(SymbolDisplay.FormatLiteral(Hlsl,quote:true)).Append(";\n");
    private static string NewKernel(string Name,string Hlsl,string Text)=>
        $"new {Effects}EffectKernel({SymbolDisplay.FormatLiteral(Name,quote:true)},\"{KernelKey.Of(Hlsl)}\",{SymbolDisplay.FormatLiteral(Text,quote:true)})";

    private sealed class Emission(Compilation Compilation,INamedTypeSymbol Effect,KernelProgram Program,KernelParticles Particles) {
        private const string FrameName="CSharpGameEngine.Effects.EffectFrame";
        private readonly StringBuilder Text=new();
        private readonly string Holder=Effect.Name+"Effect";
        private readonly string EffectType=Effect.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        /// <summary>段の引数に書かれた型。名前から引く。</summary>
        private readonly Dictionary<string,ITypeSymbol>Types=Effect.GetMembers().OfType<IMethodSymbol>().Where(static Method=>Method.IsStatic).SelectMany(static Method=>Method.Parameters)
            .GroupBy(static Parameter=>Parameter.Type.ToDisplayString()).ToDictionary(static Group=>Group.Key,static Group=>Group.First().Type);
        internal List<string>Systems { get; }=[];

        private void Line(string Line)=>this.Text.Append(Line).Append('\n');
        private string Full(string TypeName)=>this.Types[TypeName].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        /// <summary>同じ Entity から読む、効果でない部品。</summary>
        private IEnumerable<KernelStruct>Others=>Particles.Inputs.Where(Input=>Input.TypeName!=FrameName&&Input.TypeName!=Effect.ToDisplayString()&&!this.IsSource(Input));
        /// <summary>場面から集める値。</summary>
        private KernelStruct[]Sources=>[..Particles.Inputs.Where(this.IsSource)];
        private bool IsSource(KernelStruct Input)=>KernelContext.IsSource(this.Types[Input.TypeName]);

        internal string Write(){
            var Language=LanguageOf(Compilation);
            this.Line("// <auto-generated/>");
            this.Line("#nullable enable");
            var Kernels=Program.Passes.Select((Pass,Index)=>(Name:Effect.Name+"."+Pass.Kind+Index,Hlsl:Program.Write(Pass,KernelLanguage.Hlsl),Pass)).ToArray();
            string Kernel((string Name,string Hlsl,KernelPass Pass)Item){
                var Own=string.Empty;
                if(Language!=KernelLanguage.Hlsl){ Own=Program.Write(Item.Pass,Language); }
                return NewKernel(Item.Name,Item.Hlsl,Own);
            }
            if(Language==KernelLanguage.Hlsl){
                this.Line("namespace CSharpGameEngine.Generated {");
                this.Line("internal static partial class "+ShaderHolder+" {");
                var Prefix=new string([..Effect.ToDisplayString().Select(static Letter=>{
                    if(char.IsLetterOrDigit(Letter)){ return Letter; }
                    return '_';
                })]);
                foreach(var (Item,Index) in Kernels.Select(static (Item,Index)=>(Item,Index))){ AppendShader(this.Text,Prefix+"_"+Index,Item.Hlsl); }
                this.Line("}");
                this.Line("}");
            }
            if(!Effect.ContainingNamespace.IsGlobalNamespace){ this.Line("namespace "+Effect.ContainingNamespace.ToDisplayString()+" {"); }
            this.Line($"internal static class {this.Holder} {{");
            this.Line($"    internal static readonly {Effects}EffectProgram Program=new(){{");
            this.Line($"        Name={SymbolDisplay.FormatLiteral(Effect.ToDisplayString(),quote:true)},Capacity={Program.Capacity},Stride={Program.Stride},AgeWord={Particles.AgeWord},LifeWord={Particles.LifeWord},OwnerWord={Particles.OwnerWord},RowWords={Particles.RowWords},CellWords={Program.CellWords},");
            if(Particles.Loop is not null){ this.Line("        IsStill=true,"); }
            this.Line("        Shared=global::CSharpGameEngine.Generated.EffectSharedSet.Kernels,");
            var Updates=Kernels.Where(static Item=>Item.Pass.Kind is KernelPassKind.Update or KernelPassKind.Continue or KernelPassKind.Cells).ToArray();
            this.Line($"        Updates=[{string.Join(",\n            ",Updates.Select(Kernel))}],");
            if(Program.Boxes is { } Boxes){
                this.Line($"        Turns=[{string.Join(",",Updates.Select(static Item=>{
                    if(Item.Pass.Kind==KernelPassKind.Cells){ return Item.Pass.Turns; }
                    return 0;
                }))}],");
                this.Line($"        Boxes=new({Boxes.Words},{Boxes.Sums},{Boxes.Cells},{Boxes.Boxes}),");
            }
            this.Line("        Drawings=[");
            var Key="null";
            var Drawing=0;
            foreach(var Item in Kernels){
                if(Item.Pass.Kind==KernelPassKind.Key){ Key=Kernel(Item); }
                if(Item.Pass.Kind is not(KernelPassKind.Draw or KernelPassKind.Fog)){ continue; }
                var Shown=Particles.Drawings[Drawing++];
                var Mesh=string.Empty;
                if(Shown.Mesh is not null){ Mesh="{ Mesh="+SymbolDisplay.FormatLiteral(Shown.Mesh,quote:true)+" }"; }
                var Vertex=string.Empty;
                if(Particles.Loop is not null&&Language==KernelLanguage.Glsl){ Vertex=",VertexText:"+SymbolDisplay.FormatLiteral(Program.Write(Item.Pass,KernelLanguage.GlslVertex),quote:true); }
                this.Line($"            new({Effects}EffectLook.{Shown.Look},{Kernel(Item)},{Key}{Vertex}){Mesh},");
                Key="null";
            }
            this.Line("        ],");
            this.Line("    };");
            this.WriteRow();
            for(var Kind=0;Kind<Particles.Births.Length;Kind++){
                if(Particles.Births[Kind].Event is { } Event){
                    this.Line($"    internal static void WriteEvent{Kind}(ref {Effects}EffectWriter Writer,in {Effects}EffectFrame Frame,in {this.Full(Event.TypeName)} Event){{");
                    foreach(var Member in Event.Members){ this.WriteValue("Event."+Member,this.TypeOf(Event.TypeName,Member),0); }
                    this.Line("    }");
                }
            }
            this.Line("}");
            this.WriteTick();
            for(var Kind=0;Kind<Particles.Births.Length;Kind++){
                if(Particles.Births[Kind].Event is { } Event){ this.WriteReaction(Kind,Particles.Births[Kind],Event); }
            }
            this.WriteShow();
            if(!Effect.ContainingNamespace.IsGlobalNamespace){ this.Line("}"); }
            return this.Text.ToString();
        }

        private string RowParameters=>$"in {this.EffectType} Effect"+string.Concat(this.Others.Select((Input,Index)=>$",in {this.Full(Input.TypeName)} Other{Index}"));
        private string RowArguments=>"in Effect"+string.Concat(this.Others.Select(static (_,Index)=>",in Other"+Index));
        private void WriteRow(){
            this.Line($"    internal static void Write(ref {Effects}EffectWriter Writer,in {Effects}EffectFrame Frame,{this.RowParameters}{string.Concat(this.Sources.Select(static (_,Index)=>",uint[] Source"+Index))}){{");
            var Other=0;
            var Gathered=0;
            foreach(var Input in Particles.Inputs){
                if(this.IsSource(Input)){
                    this.Line($"        Writer.Write(Source{Gathered++});");
                    continue;
                }
                var Source="Effect";
                if(Input.TypeName==FrameName){
                    Source="Frame";
                }else if(Input.TypeName!=Effect.ToDisplayString()){
                    Source="Other"+Other++;
                }
                foreach(var Member in Input.Members){ this.WriteValue(Source+"."+Member,this.TypeOf(Input.TypeName,Member),0); }
            }
            this.Line("    }");
        }
        private ITypeSymbol TypeOf(string TypeName,string Member)=>this.Types[TypeName].GetMembers(Member).Select(static Item=>Item switch{ IFieldSymbol Field=>Field.Type,IPropertySymbol Property=>Property.Type,_=>null }).First(static Type=>Type is not null)!;
        /// <summary>変換器が決めた語の順は、宣言した順と同じである。</summary>
        private void WriteValue(string Source,ITypeSymbol Type,int Depth){
            if(KernelContext.IsPlace(Type)){
                this.Line($"        Writer.Write(Frame.Local({Source}));");
            }else if(Type.TypeKind==TypeKind.Enum){
                this.Line($"        Writer.Write(({((INamedTypeSymbol)Type).EnumUnderlyingType!.ToDisplayString()}){Source});");
            }else if(KernelContext.IsCurve(Type)){
                this.Line($"        Writer.Write({Source});");
            }else if(IsMixed(Type)&&Type.SpecialType!=SpecialType.System_Boolean){
                // bool と曲線は GPU では 1 語なので、まとめて写せない。
                foreach(var Field in FieldsOf(Type)){
                    var Name=Field.Name;
                    if(Field.AssociatedSymbol is { } Owner){ Name=Owner.Name; }
                    this.WriteValue(Source+"."+Name,Field.Type,Depth+1);
                }
            }else if(Type.SpecialType==SpecialType.None){
                this.Line("        { "+$"var Value={Source}; Writer.Copy(in Value);"+" }");
            }else{
                this.Line($"        Writer.Write({Source});");
            }
        }
        private static IEnumerable<IFieldSymbol>FieldsOf(ITypeSymbol Type)=>Type.GetMembers().OfType<IFieldSymbol>().Where(static Field=>!Field.IsStatic);
        private static bool IsMixed(ITypeSymbol Type)=>Type.SpecialType==SpecialType.System_Boolean||KernelContext.IsCurve(Type)||Type.SpecialType==SpecialType.None&&Type.TypeKind==TypeKind.Struct&&FieldsOf(Type).Any(static Field=>IsMixed(Field.Type));

        private string Setting(string Name,string Type,string Missing){
            var Found=Effect.GetMembers(Name).OfType<IFieldSymbol>().Any(Field=>!Field.IsStatic&&Field.DeclaredAccessibility==Accessibility.Public&&Field.Type.ToDisplayString()==Type);
            if(Found){ return "Effect."+Name; }
            return Missing;
        }
        private string Kind=>$"{this.Holder}.Program,{Particles.Births.Length},State.FixedTickRate";
        private string Place=>$"!Effects.TryPose(Entity,State.World,out var Pose)||Group.Place(Entity,in Pose,{this.Setting("Seed","uint","0u")},{this.Setting("Importance","float","0f")}) is not {{ }} Placed";
        private void WriteSystem(string Name,string Attributes,string Parameters,Action WriteBody){
            this.Systems.Add(Name);
            if(Attributes.Length>0){ this.Line(Attributes); }
            this.Line($"internal struct {Name}:{Entities}ISystem {{");
            this.Line($"    public void Update({Parameters},{Effects}EffectServer Effects,in {Entities}State State){{");
            WriteBody();
            this.Line("    }");
            this.Line("}");
        }
        /// <summary>場面から集めた値を渡す引数。</summary>
        private string SourceArguments(Func<string,string>Read)=>string.Concat(this.Sources.Select(Input=>","+Read(this.Full(Input.TypeName))));
        private string Reach=>this.Setting("Reach","float","10f");
        private static string Phase(string Name)=>$"[{Entities}SystemPhase({Entities}SystemPhase.{Name})]";
        private static string Before(string Name)=>$"[{Entities}RunsBefore(typeof({Effects}{Name}))]";
        private static string After(string Name)=>$"[{Entities}RunsAfter(typeof({Effects}{Name}))]";
        private static string Whole(string Name)=>$"(int)Effect.{Name}";

        private void WriteTick()=>this.WriteSystem(this.Holder+"Tick",Phase("PostPhysics")+After("EffectSceneReady")+Before("EffectTickCommit"),$"{Entities}Entity Entity,{this.RowParameters}",()=>{
            // 時刻を外から決める効果は、1 度に 0 回か、何回か進める。
            this.Line($"        var Group=Effects.Open(Entity,{this.Kind});");
            this.Line("        for(var Turn=0;Turn<Group.Turns;Turn++){");
            this.Line($"        if({this.Place}){{ return; }}");
            // 状態を持たない粒は、描くときの値だけで決まる。
            if(Particles.Loop is not null){
                if(this.Sources.Length>0){
                    this.Line("        for(var Anchor=0;Anchor<Placed.AnchorCount;Anchor++){");
                    this.Line("            var Frame=Group.FrameOf(Placed,Anchor);");
                    foreach(var Input in this.Sources){ this.Line($"            Effects.Gather<{this.Full(Input.TypeName)}>(Entity,Placed,Anchor,in Frame,{this.Reach});"); }
                    this.Line("        }");
                }
                this.WriteEndTurn();
                return;
            }
            this.Line("        for(var Anchor=0;Anchor<Placed.AnchorCount;Anchor++){");
            this.Line("            var Writer=Group.Row(Placed,Anchor,out var Frame);");
            this.Line($"            {this.Holder}.Write(ref Writer,in Frame,{this.RowArguments}{this.SourceArguments(Type=>$"Effects.Gather<{Type}>(Entity,Placed,Anchor,in Frame,{this.Reach})")});");
            this.Line("        }");
            if(Program.Boxes is { } Boxes){ this.Line($"        Group.Box(Placed,Effect.{Boxes.Size},Effect.{Boxes.Resolution});"); }
            for(var Kind=0;Kind<Particles.Births.Length;Kind++){
                var Birth=Particles.Births[Kind];
                if(Birth.Event is { } Event){
                    var Count="1";
                    if(Birth.Count is { } Named){ Count=Whole(Named); }
                    this.Line($"        foreach(ref readonly var Event in Group.Heard<{this.Full(Event.TypeName)}>({Kind})){{");
                    this.Line($"            var Writer=Group.React(Placed,{Kind},{Count},{Event.Words},out var Frame);");
                    this.Line($"            {this.Holder}.WriteEvent{Kind}(ref Writer,in Frame,in Event);");
                    this.Line("        }");
                }else if(Birth.PerSecond is { } PerSecond){
                    this.Line($"        Group.Emit(Placed,{Kind},Effect.{PerSecond});");
                }else{
                    this.Line($"        Group.Burst(Placed,{Kind},{Whole(Birth.Count!)});");
                }
            }
            this.WriteEndTurn();
        });
        private void WriteEndTurn(){
            this.Line("        Group.EndTurn();");
            this.Line("        }");
        }
        /// <summary>出来事をためる System。段階（phase）は書かないので、出来事を送る System の後ろに自動で並ぶ。粒は、次に値を集めるときに生まれる。</summary>
        private void WriteReaction(int Kind,KernelBirthStage Birth,KernelStruct Event)=>
            this.WriteSystem(this.Holder+Birth.Name,string.Empty,$"in {this.Full(Event.TypeName)} Event",()=>this.Line($"        Effects.Hear({this.Kind},{Kind},in Event);"));
        private void WriteShow()=>this.WriteSystem(this.Holder+"Show",Phase("Presentation")+After("EffectShowBegin")+Before("EffectShowCommit"),$"{Entities}Entity Entity,{this.RowParameters}",()=>{
            this.Line($"        if(Effects.Find(Entity,{this.Holder}.Program) is not {{ }} Group||Group.Find(Entity) is not {{ }} Placed){{ return; }}");
            this.Line("        for(var Anchor=0;Anchor<Placed.AnchorCount;Anchor++){");
            this.Line("            var Writer=Group.Show(Placed,Anchor,Effects.CenterOf(Placed),out var Frame);");
            this.Line($"            {this.Holder}.Write(ref Writer,in Frame,{this.RowArguments}{this.SourceArguments(static Type=>$"Effects.Kept<{Type}>(Placed,Anchor)")});");
            this.Line("        }");
            if(Program.Boxes is not null){ this.Line("        Group.ShowBox(Placed);"); }
            for(var Drawing=0;Drawing<Particles.Drawings.Length;Drawing++){
                var Shown=Particles.Drawings[Drawing];
                if(!Shown.IsVolume){ continue; }
                var (Color,Strength)=("global::System.Numerics.Vector3.One","0f");
                if(Shown.Color is { } Named){ Color="Effect."+Named; }
                if(Shown.Strength is { } Lit){ Strength="Effect."+Lit; }
                this.Line($"        Group.Fog(Placed,{Drawing},{Color},{Strength});");
            }
            if(Particles.Loop is { } Loop){ this.Line($"        Group.Loop(Placed,{Whole(Loop.Count)},Effect.{Loop.Life});"); }
        });
    }
}
