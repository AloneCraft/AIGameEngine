using System.Buffers.Binary;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>GLB の数値の並び 1 つ。型を変えずに、選んだ物だけを抜き出せる。</summary>
internal sealed record DccGlbValues(byte[] Data,int ComponentType,string Type,int Count,bool Normalized){
    private static int SizeOf(int ComponentType)=>ComponentType switch{
        5120 or 5121=>1,
        5122 or 5123=>2,
        5125 or 5126=>4,
        _=>throw new InvalidDataException(T("GLB の数値の種類を読めません。","Cannot read the GLB numeric type.","No se puede leer el tipo numérico del GLB.","无法读取 GLB 的数值类型。","GLB의 수치 타입을 읽을 수 없습니다.")),
    };

    internal int Width=>this.Type switch{
        "SCALAR"=>1,
        "VEC2"=>2,
        "VEC3"=>3,
        "VEC4"=>4,
        _=>throw new InvalidDataException(T("GLB の頂点に、行列は使えません。","GLB vertices cannot use matrices.","Los vértices de un GLB no pueden usar matrices.","GLB 的顶点不能使用矩阵。","GLB의 정점에 행렬은 사용할 수 없습니다.")),
    };

    internal int Stride=>SizeOf(this.ComponentType)*this.Width;

    internal float Number(int Item,int Axis){
        var At=this.Data.AsSpan(Item*this.Stride+Axis*SizeOf(this.ComponentType));
        var (Value,Most)=this.ComponentType switch{
            5120=>((float)(sbyte)At[0],127f),
            5121=>(At[0],255f),
            5122=>(BinaryPrimitives.ReadInt16LittleEndian(At),32767f),
            5123=>(BinaryPrimitives.ReadUInt16LittleEndian(At),65535f),
            5125=>(BinaryPrimitives.ReadUInt32LittleEndian(At),1f),
            _=>(BinaryPrimitives.ReadSingleLittleEndian(At),1f),
        };
        if(!this.Normalized){return Value;}
        return Math.Max(-1f,Value/Most);
    }

    internal DccGlbValues Pick(int[] Items){
        var Size=this.Stride;
        var Picked=new byte[Items.Length*Size];
        for(var Index=0;Index<Items.Length;Index++){this.Data.AsSpan(Items[Index]*Size,Size).CopyTo(Picked.AsSpan(Index*Size));}
        return this with{Data=Picked,Count=Items.Length};
    }
}

internal sealed partial class DccGlbFile{
    /// <summary>数値の並びを、すき間と差分（sparse）をならして読む。</summary>
    internal DccGlbValues Read(int Accessor){
        var Entry=this.Array("accessors")[Accessor]!.AsObject();
        var Result=new DccGlbValues([],(int)Entry["componentType"]!,(string)Entry["type"]!,(int)Entry["count"]!,(bool?)Entry["normalized"]??false);
        var Size=Result.Stride;
        Result=Result with{Data=new byte[checked(Size*Result.Count)]};
        if(Entry["bufferView"]!=null){this.Copy(Entry,Size,Result.Count,(Index,Value)=>Value.CopyTo(Result.Data.AsSpan(Index*Size)));}
        if(Entry["sparse"] is JsonObject Sparse){
            var Changed=(int)Sparse["count"]!;
            var Kind=(int)Sparse["indices"]!["componentType"]!;
            var Places=new int[Changed];
            this.Copy(Sparse["indices"]!.AsObject(),Kind switch{5121=>1,5123=>2,_=>4},Changed,(Index,Value)=>Places[Index]=Value.Length switch{
                1=>Value[0],
                2=>BinaryPrimitives.ReadUInt16LittleEndian(Value),
                _=>checked((int)BinaryPrimitives.ReadUInt32LittleEndian(Value)),
            });
            this.Copy(Sparse["values"]!.AsObject(),Size,Changed,(Index,Value)=>Value.CopyTo(Result.Data.AsSpan(Places[Index]*Size)));
        }
        return Result;
    }

    private delegate void Taker(int Index,ReadOnlySpan<byte> Value);

    private void Copy(JsonObject Holder,int Size,int Count,Taker Take){
        var View=this.Array("bufferViews")[(int)Holder["bufferView"]!]!.AsObject();
        var Start=((int?)View["byteOffset"]??0)+((int?)Holder["byteOffset"]??0);
        var Step=(int?)View["byteStride"]??Size;
        var Bytes=this.Binary.GetBuffer().AsSpan(0,(int)this.Binary.Length);
        if(Count>0&&(Start<0||(long)Start+(long)Step*(Count-1)+Size>Bytes.Length)){throw new InvalidDataException(T("GLB の数値が、ファイルの終わりを越えています。","GLB numeric data goes past the end of the file.","Los datos numéricos del GLB superan el final del archivo.","GLB 的数值超出了文件末尾。","GLB의 수치가 파일 끝을 넘었습니다."));}
        for(var Index=0;Index<Count;Index++){Take(Index,Bytes.Slice(Start+Index*Step,Size));}
    }

    /// <summary>抜き出した並びを、同じ型のまま足す。</summary>
    internal int Add(DccGlbValues Values,bool WithRange){
        JsonArray? Min=null,Max=null;
        if(WithRange){
            (Min,Max)=([],[]);
            for(var Axis=0;Axis<Values.Width;Axis++){
                var (Low,High)=(float.MaxValue,float.MinValue);
                for(var Item=0;Item<Values.Count;Item++){
                    var Value=(Values with{Normalized=false}).Number(Item,Axis);
                    (Low,High)=(Math.Min(Low,Value),Math.Max(High,Value));
                }
                Min.Add(Low);
                Max.Add(High);
            }
        }
        // 1 件の大きさが 4 の倍数でない並びは、頂点として読めないので、すき間を入れる
        var Size=Values.Stride;
        var Step=(Size+3)/4*4;
        var Data=Values.Data;
        if(Step!=Size){
            Data=new byte[Step*Values.Count];
            for(var Item=0;Item<Values.Count;Item++){Values.Data.AsSpan(Item*Size,Size).CopyTo(Data.AsSpan(Item*Step));}
        }
        var Added=this.AddAccessor(Data,Values.ComponentType,Values.Type,Values.Count,34962,Min,Max);
        var Entry=this.Array("accessors")[Added]!.AsObject();
        if(Values.Normalized){Entry["normalized"]=true;}
        if(Step!=Size){this.Array("bufferViews")[(int)Entry["bufferView"]!]!["byteStride"]=Step;}
        return Added;
    }
}
