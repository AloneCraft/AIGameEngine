using System.Numerics;

namespace CSharpGameEngine.Rendering;

/// <summary>文字 1 つを置く場所。em を 1 とした長さで、X は右、Y は上。</summary>
public readonly record struct SolidGlyphPlace(int CodePoint,float X,float Y);

/// <summary>
/// 字体の距離の絵から、厚みのある文字の形を作る。輪郭をたどって多角形にし、表・裏・側面の三角形にする。高さ 1 em、厚み 1 の形を 1 文字に 1 つだけ作り、
/// 大きさと厚みは置くときの拡大で決める。表の面は -F を向くので、+F へ向かって見ると正しく読める。
/// </summary>
public static class GlyphSolid {
    /// <summary>輪郭を間引くときに許すずれ（em）。</summary>
    private const float Tolerance=0.0025f;
    /// <summary>これより小さい輪郭（em の 2 乗）は、絵の乱れとして捨てる。</summary>
    private const float SmallestArea=0.0002f;

    /// <summary>文字を並べる。基準点は、段落の横はそろえ方、縦は中央。<paramref name="EmptyLineHeight"/> は空の行の高さ（em。0 以下ならほかの行と同じ）。</summary>
    public static List<SolidGlyphPlace> Layout(FontAtlas Font,string Text,TextAlignment Alignment,float EmptyLineHeight=0f){
        ArgumentNullException.ThrowIfNull(Font);
        ArgumentNullException.ThrowIfNull(Text);
        List<SolidGlyphPlace>Result=[];
        var Lines=Text.Replace("\r",string.Empty,StringComparison.Ordinal).Split('\n');
        if(!(EmptyLineHeight>0f)){ EmptyLineHeight=Font.LineHeight; }
        var Empty=Lines.Count(static Line=>Line.Length==0);
        var Top=((Lines.Length-Empty)*Font.LineHeight+Empty*EmptyLineHeight)/2f;
        for(var Line=0;Line<Lines.Length;Line++){
            if(Lines[Line].Length==0){
                Top-=EmptyLineHeight;
                continue;
            }
            var Width=0f;
            foreach(var Rune in Lines[Line].EnumerateRunes()){ if(Find(Font,Rune.Value,out var Glyph)){ Width+=Glyph.Advance; } }
            var X=Alignment switch { TextAlignment.Center=>-Width/2f,TextAlignment.Right=>-Width,_=>0f };
            var Baseline=Top-Font.Ascent;
            Top-=Font.LineHeight;
            foreach(var Rune in Lines[Line].EnumerateRunes()){
                if(!Find(Font,Rune.Value,out var Glyph)){ continue; }
                if(Glyph.HasQuad){ Result.Add(new(Glyph.CodePoint,X,Baseline)); }
                X+=Glyph.Advance;
            }
        }
        return Result;
    }

    private static bool Find(FontAtlas Font,int CodePoint,out FontGlyph Glyph)=>Font.TryGetGlyph(CodePoint,out Glyph)||Font.TryGetGlyph('?',out Glyph);

    /// <summary>文字の形。描く所の無い文字は null。</summary>
    public static StageMeshCreateInfo?Build(FontAtlas Font,in FontGlyph Glyph){
        ArgumentNullException.ThrowIfNull(Font);
        var Loops=Outline(Font,Glyph);
        if(Loops.Count==0){ return null; }
        List<Vector3>Positions=[];
        List<Vector3>Normals=[];
        List<uint>Indices=[];
        foreach(var Shape in Group(Loops)){
            var Flat=Join(Shape);
            var Triangles=Triangulate(Flat);
            foreach(var Back in (ReadOnlySpan<bool>)[false,true]){
                var Start=(uint)Positions.Count;
                foreach(var Point in Flat){
                    Positions.Add(new(Point,Back?1f:0f));
                    Normals.Add(new(0f,0f,Back?1f:-1f));
                }
                for(var Index=0;Index<Triangles.Count;Index+=3){
                    // 多角形は左回り。面の表は、頂点を右回りに並べた側。
                    Indices.Add(Start+(uint)Triangles[Index]);
                    Indices.Add(Start+(uint)Triangles[Index+(Back?2:1)]);
                    Indices.Add(Start+(uint)Triangles[Index+(Back?1:2)]);
                }
            }
            foreach(var Loop in Shape){ AddSide(Loop,Positions,Normals,Indices); }
        }
        var Tangents=new Vector4[Positions.Count];
        for(var Index=0;Index<Tangents.Length;Index++){ Tangents[Index]=StageMeshGeometry.ArbitraryTangentFor(Normals[Index]); }
        return new StageMeshCreateInfo { Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=new Vector2[Positions.Count],Indices=Indices };
    }

    private static void AddSide(List<Vector2>Loop,List<Vector3>Positions,List<Vector3>Normals,List<uint>Indices){
        for(var Index=0;Index<Loop.Count;Index++){
            var From=Loop[Index];
            var To=Loop[(Index+1)%Loop.Count];
            var Along=Vector2.Normalize(To-From);
            // 中身は進む向きの左にある。外は右。
            var Normal=new Vector2(Along.Y,-Along.X);
            var Start=(uint)Positions.Count;
            var Before=Loop[(Index+Loop.Count-1)%Loop.Count];
            var After=Loop[(Index+2)%Loop.Count];
            var First=Soften(Normal,From-Before);
            var Second=Soften(Normal,After-To);
            Positions.Add(new(From,0f));
            Positions.Add(new(To,0f));
            Positions.Add(new(To,1f));
            Positions.Add(new(From,1f));
            Normals.Add(new(First,0f));
            Normals.Add(new(Second,0f));
            Normals.Add(new(Second,0f));
            Normals.Add(new(First,0f));
            foreach(var Corner in (ReadOnlySpan<uint>)[0,2,1,0,3,2]){ Indices.Add(Start+Corner); }
        }
    }

    /// <summary>隣の辺との角が浅ければ丸く、深ければ角を立てる。</summary>
    private static Vector2 Soften(Vector2 Normal,Vector2 Neighbour){
        var Along=Vector2.Normalize(Neighbour);
        var Other=new Vector2(Along.Y,-Along.X);
        if(Vector2.Dot(Normal,Other)<0.8f){ return Normal; }
        return Vector2.Normalize(Normal+Other);
    }

    /// <summary>距離の絵で、濃さが半分の所をたどった輪。中身が進む向きの左に来る（外の輪は左回り、穴は右回り）。</summary>
    private static List<List<Vector2>> Outline(FontAtlas Font,in FontGlyph Glyph){
        List<List<Vector2>>Loops=[];
        if(!Glyph.HasQuad){ return Loops; }
        var Left=(int)MathF.Round(Glyph.U0*Font.AtlasWidth);
        var Top=(int)MathF.Round(Glyph.V0*Font.AtlasHeight);
        var Width=(int)MathF.Round(Glyph.U1*Font.AtlasWidth)-Left;
        var Height=(int)MathF.Round(Glyph.V1*Font.AtlasHeight)-Top;
        if(Width<2||Height<2){ return Loops; }
        var Values=new float[(Width+2)*(Height+2)];
        Array.Fill(Values,-0.5f);
        var Distance=Font.Distance;
        for(var Y=0;Y<Height;Y++){
            // 絵は上の行から並ぶ。ここでは下の行から並べる。
            for(var X=0;X<Width;X++){ Values[(Height-Y)*(Width+2)+X+1]=Distance[(Top+Y)*Font.AtlasWidth+Left+X]/255f-0.5f+1e-5f; }
        }
        var Next=new Dictionary<(int X,int Y,bool Up),(int X,int Y,bool Up)>();
        for(var Y=0;Y<=Height;Y++){
            for(var X=0;X<=Width;X++){
                var A=At(X,Y)>0f;
                var B=At(X+1,Y)>0f;
                var C=At(X+1,Y+1)>0f;
                var D=At(X,Y+1)>0f;
                (int X,int Y,bool Up)Bottom=(X,Y,false),Right=(X+1,Y,true),Upper=(X,Y+1,false),Start=(X,Y,true);
                // 四隅のうち、中にある所を左に見ながら進む線。
                if(A&&C&&!B&&!D||B&&D&&!A&&!C){
                    var Solid=At(X,Y)+At(X+1,Y)+At(X+1,Y+1)+At(X,Y+1)>0f;
                    if(A==Solid){ Next[A?Bottom:Right]=A?Right:Upper;Next[A?Upper:Start]=A?Start:Bottom; }
                    else{ Next[A?Bottom:Right]=A?Start:Bottom;Next[A?Upper:Start]=A?Right:Upper; }
                    continue;
                }
                (int,int,bool)?From=null;
                (int,int,bool)?To=null;
                // 辺を左回りにたどり、中から外へ出る所から、外から中へ入る所へつなぐ。
                Cross(A,B,Bottom);
                Cross(B,C,Right);
                Cross(C,D,Upper);
                Cross(D,A,Start);
                if(From is { } Out&&To is { } In){ Next[Out]=In; }
                void Cross(bool First,bool Second,(int,int,bool)Edge){
                    if(First&&!Second){ From=Edge; } else if(!First&&Second){ To=Edge; }
                }
            }
        }
        var Scale=new Vector2((Glyph.PlaneRight-Glyph.PlaneLeft)/Width,(Glyph.PlaneTop-Glyph.PlaneBottom)/Height);
        var Origin=new Vector2(Glyph.PlaneLeft,Glyph.PlaneBottom);
        while(Next.Count>0){
            var Begin=Next.Keys.First();
            var Edge=Begin;
            List<Vector2>Loop=[];
            while(Next.Remove(Edge,out var Following)){
                Loop.Add(Origin+(PointOn(Edge)-new Vector2(0.5f))*Scale);
                Edge=Following;
            }
            var Simple=Simplify(Loop);
            if(Simple.Count>=3&&MathF.Abs(Area(Simple))>SmallestArea){ Loops.Add(Simple); }
        }
        return Loops;

        float At(int X,int Y)=>Values[Y*(Width+2)+X];
        Vector2 PointOn((int X,int Y,bool Up)Edge){
            var First=At(Edge.X,Edge.Y);
            var Second=Edge.Up?At(Edge.X,Edge.Y+1):At(Edge.X+1,Edge.Y);
            var Part=First/(First-Second);
            return Edge.Up?new(Edge.X,Edge.Y+Part):new(Edge.X+Part,Edge.Y);
        }
    }

    private static float Area(List<Vector2>Loop){
        var Sum=0f;
        for(var Index=0;Index<Loop.Count;Index++){ Sum+=Turn(Loop[Index],Loop[(Index+1)%Loop.Count]); }
        return Sum/2f;
    }
    private static float Turn(Vector2 Left,Vector2 Right)=>Left.X*Right.Y-Left.Y*Right.X;
    private static float Turn(Vector2 A,Vector2 B,Vector2 C)=>Turn(B-A,C-A);

    /// <summary>ずれが小さい点を間引く（Douglas-Peucker）。</summary>
    private static List<Vector2> Simplify(List<Vector2>Loop){
        if(Loop.Count<4){ return Loop; }
        var Far=0;
        for(var Index=1;Index<Loop.Count;Index++){
            if(Vector2.DistanceSquared(Loop[0],Loop[Index])>Vector2.DistanceSquared(Loop[0],Loop[Far])){ Far=Index; }
        }
        var Keep=new bool[Loop.Count+1];
        Keep[0]=Keep[Far]=true;
        Split(0,Far);
        Split(Far,Loop.Count);
        List<Vector2>Result=[];
        for(var Index=0;Index<Loop.Count;Index++){ if(Keep[Index]){ Result.Add(Loop[Index]); } }
        return Result;

        void Split(int From,int To){
            var Start=Loop[From];
            var Line=Loop[To%Loop.Count]-Start;
            var Length=Line.Length();
            var Worst=Tolerance;
            var Best=-1;
            for(var Index=From+1;Index<To;Index++){
                var Offset=Loop[Index]-Start;
                var Away=Length>1e-6f?MathF.Abs(Turn(Line,Offset))/Length:Offset.Length();
                if(Away>Worst){ Worst=Away;Best=Index; }
            }
            if(Best<0){ return; }
            Keep[Best]=true;
            Split(From,Best);
            Split(Best,To);
        }
    }

    /// <summary>外の輪ごとに、その中の穴をまとめる。先頭が外の輪。</summary>
    private static List<List<List<Vector2>>> Group(List<List<Vector2>>Loops){
        List<List<List<Vector2>>>Shapes=[];
        foreach(var Loop in Loops.Where(static Loop=>Area(Loop)>0f).OrderBy(Area)){ Shapes.Add([Loop]); }
        foreach(var Hole in Loops.Where(static Loop=>Area(Loop)<0f)){
            // 入れ子になった外の輪（「回」など）では、いちばん小さい輪の穴になる。
            Shapes.FirstOrDefault(Shape=>Contains(Shape[0],Hole[0]))?.Add(Hole);
        }
        return Shapes;
    }

    private static bool Contains(List<Vector2>Loop,Vector2 Point){
        var Inside=false;
        for(int Index=0,Before=Loop.Count-1;Index<Loop.Count;Before=Index++){
            var A=Loop[Index];
            var B=Loop[Before];
            if(A.Y>Point.Y!=B.Y>Point.Y&&Point.X<(B.X-A.X)*(Point.Y-A.Y)/(B.Y-A.Y)+A.X){ Inside=!Inside; }
        }
        return Inside;
    }

    /// <summary>穴と外の輪を橋でつなぎ、1 つの輪にする。</summary>
    private static List<Vector2> Join(List<List<Vector2>>Shape){
        List<Vector2>Result=[..Shape[0]];
        foreach(var Hole in Shape.Skip(1).OrderByDescending(static Loop=>Loop.Max(static Point=>Point.X))){
            var Start=0;
            for(var Index=1;Index<Hole.Count;Index++){ if(Hole[Index].X>Hole[Start].X){ Start=Index; } }
            var Best=-1;
            for(var Index=0;Index<Result.Count;Index++){
                if(Best>=0&&Vector2.DistanceSquared(Result[Index],Hole[Start])>=Vector2.DistanceSquared(Result[Best],Hole[Start])||!Sees(Result,Index,Hole[Start])){ continue; }
                if(Shape.Skip(1).Any(Other=>Blocks(Other,Hole[Start],Result[Index]))){ continue; }
                Best=Index;
            }
            if(Best<0){ continue; }
            List<Vector2>Bridge=[];
            for(var Index=0;Index<=Hole.Count;Index++){ Bridge.Add(Hole[(Start+Index)%Hole.Count]); }
            Bridge.Add(Result[Best]);
            Result.InsertRange(Best+1,Bridge);
        }
        return Result;
    }

    private static bool Sees(List<Vector2>Loop,int Corner,Vector2 Point){
        var Here=Loop[Corner];
        var Before=Loop[(Corner+Loop.Count-1)%Loop.Count];
        var After=Loop[(Corner+1)%Loop.Count];
        // 角の内側から出る線だけを使う。
        var Inside=Turn(Before,Here,After)>=0f
            ?Turn(Before,Here,Point)>0f&&Turn(Here,After,Point)>0f
            :Turn(Before,Here,Point)>0f||Turn(Here,After,Point)>0f;
        return Inside&&!Blocks(Loop,Point,Here);
    }

    private static bool Blocks(List<Vector2>Loop,Vector2 From,Vector2 To){
        for(var Index=0;Index<Loop.Count;Index++){
            var A=Loop[Index];
            var B=Loop[(Index+1)%Loop.Count];
            if(A==From||B==From||A==To||B==To){ continue; }
            if(Turn(From,To,A)>0f!=Turn(From,To,B)>0f&&Turn(A,B,From)>0f!=Turn(A,B,To)>0f){ return true; }
        }
        return false;
    }

    /// <summary>左回りの輪を三角形に分ける（耳を切り落とす方法）。</summary>
    private static List<int> Triangulate(List<Vector2>Loop){
        List<int>Rest=[..Enumerable.Range(0,Loop.Count)];
        List<int>Result=[];
        while(Rest.Count>2){
            var Cut=-1;
            var Best=float.NegativeInfinity;
            for(var Index=0;Index<Rest.Count;Index++){
                var A=Loop[Rest[(Index+Rest.Count-1)%Rest.Count]];
                var B=Loop[Rest[Index]];
                var C=Loop[Rest[(Index+1)%Rest.Count]];
                var Size=Turn(A,B,C);
                if(Size<=0f){
                    // つぶれた角は、三角形を作らずに消す。
                    if(Size>-1e-9f){ Cut=Index;Best=float.PositiveInfinity;break; }
                    continue;
                }
                var Longest=MathF.Max(Vector2.DistanceSquared(A,B),MathF.Max(Vector2.DistanceSquared(B,C),Vector2.DistanceSquared(C,A)));
                var Fatness=Size/Longest;
                if(Fatness<=Best){ continue; }
                var Empty=true;
                foreach(var Other in Rest){
                    var Point=Loop[Other];
                    if(Point==A||Point==B||Point==C){ continue; }
                    if(Turn(A,B,Point)>=0f&&Turn(B,C,Point)>=0f&&Turn(C,A,Point)>=0f){ Empty=false;break; }
                }
                if(Empty){ Cut=Index;Best=Fatness; }
            }
            if(Cut<0){ break; }
            if(Best<float.PositiveInfinity){
                Result.Add(Rest[(Cut+Rest.Count-1)%Rest.Count]);
                Result.Add(Rest[Cut]);
                Result.Add(Rest[(Cut+1)%Rest.Count]);
            }
            Rest.RemoveAt(Cut);
        }
        return Result;
    }
}
