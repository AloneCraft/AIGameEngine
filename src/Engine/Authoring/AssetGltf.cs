using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

internal sealed class AssetGltf(JsonObject Model,byte[] Binary){
    private const uint Magic=0x46546C67,JsonChunk=0x4E4F534A,BinaryChunk=0x004E4942;
    private const int MaxSize=256*1024*1024;
    private static JsonArray ArrayOf(JsonObject Document,string Name)=>Document[Name] as JsonArray??[];

    /// <summary>素材の種類の表示名。<see cref="ImportedAsset.Kind"/> は比較にも使うので日本語のまま持つ。</summary>
    internal static string KindLabel(string Kind)=>Kind switch{
        "メッシュ"=>T("メッシュ","Mesh","Malla","网格","메시"),
        "スキン"=>T("スキン","Skin","Skin","蒙皮","스킨"),
        "アニメーション"=>T("アニメーション","Animation","Animación","动画","애니메이션"),
        "マテリアル"=>T("マテリアル","Material","Material","材质","머티리얼"),
        "テクスチャ"=>T("テクスチャ","Texture","Textura","纹理","텍스처"),
        "画像"=>T("画像","Image","Imagen","图像","이미지"),
        _=>Kind
    };

    /// <summary>素材の名前の表示。名前のない物に付けた「種類 番号」の名前は参照の鍵なので、表示だけ種類を訳す。</summary>
    internal static string NameLabel(string Kind,string Name)=>
        Name.StartsWith(Kind+" ",StringComparison.Ordinal)&&int.TryParse(Name.AsSpan(Kind.Length+1),out var Number)?KindLabel(Kind)+" "+Number:Name;

    /// <summary>材質を分けて持てる部分の数。</summary>
    internal int PartCount=>ArrayOf(Model,"meshes").OfType<JsonObject>().Sum(static Mesh=>ArrayOf(Mesh,"primitives").Count);

    internal static AssetGltf Read(string PathName){
        if(new FileInfo(PathName).Length>MaxSize){throw new InvalidDataException(T("モデルが 256 MiB を超えています。","The model exceeds 256 MiB.","El modelo supera 256 MiB.","模型超过 256 MiB。","모델이 256 MiB를 넘습니다."));}
        var Data=File.ReadAllBytes(PathName);
        JsonObject Model;
        byte[] OriginalBinary=[];
        if(Path.GetExtension(PathName).Equals(".glb",StringComparison.OrdinalIgnoreCase)){
            if(Data.Length<20||Word(Data,0)!=Magic||Word(Data,4)!=2||Word(Data,8)!=Data.Length||Word(Data,16)!=JsonChunk){
                throw new InvalidDataException(T("有効な GLB 2.0 ファイルが必要です。","A valid GLB 2.0 file is required.","Se necesita un archivo GLB 2.0 válido.","需要有效的 GLB 2.0 文件。","올바른 GLB 2.0 파일이 필요합니다."));
            }
            var End=checked(20+(int)Word(Data,12));
            Model=JsonNode.Parse(Data.AsSpan(20,End-20))!.AsObject();
            if(End<Data.Length){
                if(Data.Length-End<8||Word(Data,End+4)!=BinaryChunk||Word(Data,End)!=Data.Length-End-8){
                    throw new InvalidDataException(T("GLB のバイナリチャンクが不正です。","The GLB binary chunk is invalid.","El bloque binario del GLB no es válido.","GLB 的二进制块无效。","GLB 바이너리 청크가 잘못되었습니다."));
                }
                OriginalBinary=Data[(End+8)..];
            }
        }else{
            Model=JsonNode.Parse(Data)!.AsObject();
        }
        if((string?)Model["asset"]?["version"]!="2.0"){throw new InvalidDataException(T("glTF 2.0 のみ読み込めます。","Only glTF 2.0 can be loaded.","Solo se puede cargar glTF 2.0.","只能读取 glTF 2.0。","glTF 2.0만 읽을 수 있습니다."));}
        using var Combined=new MemoryStream();
        var Buffers=ArrayOf(Model,"buffers");
        var Offsets=new int[Buffers.Count];
        for(var Index=0;Index<Buffers.Count;Index++){
            var Buffer=Buffers[Index]!.AsObject();
            var Bytes=(string?)Buffer["uri"] is {} Uri?ReadResource(PathName,Uri):Index==0?OriginalBinary:
                throw new InvalidDataException(T("バッファーの参照がありません。","A buffer reference is missing.","Falta la referencia del búfer.","缺少缓冲区引用。","버퍼 참조가 없습니다."));
            var Length=(int)Buffer["byteLength"]!;
            if(Length<0||Length>Bytes.Length){throw new InvalidDataException(T("バッファーの長さが不正です。","The buffer length is invalid.","La longitud del búfer no es válida.","缓冲区长度无效。","버퍼 길이가 잘못되었습니다."));}
            Offsets[Index]=Append(Combined,Bytes.AsSpan(0,Length));
        }
        var Views=ArrayOf(Model,"bufferViews");
        foreach(var Item in Views){
            Remap(Item!.AsObject());
            if(Item["extensions"]?["EXT_meshopt_compression"] is JsonObject Compressed){Remap(Compressed);}
        }
        foreach(var Item in ArrayOf(Model,"images").OfType<JsonObject>()){
            if((string?)Item["uri"] is not {} Uri){continue;}
            var Mime=Uri.StartsWith("data:image/png;",StringComparison.OrdinalIgnoreCase)||Uri.EndsWith(".png",StringComparison.OrdinalIgnoreCase)
                ?"image/png":Uri.StartsWith("data:image/jpeg;",StringComparison.OrdinalIgnoreCase)||Uri.EndsWith(".jpeg",StringComparison.OrdinalIgnoreCase)||
                Uri.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase)?"image/jpeg":null;
            if(Mime==null){throw new InvalidDataException(T("埋め込み対象の画像は PNG または JPEG にしてください。 ","Embedded images must be PNG or JPEG. ","Las imágenes incrustadas deben ser PNG o JPEG. ","要嵌入的图像必须是 PNG 或 JPEG。 ","포함할 이미지는 PNG 또는 JPEG여야 합니다. ")+Uri);}
            var Bytes=ReadResource(PathName,Uri);
            Item["bufferView"]=Views.Count;
            Item["mimeType"]=Mime;
            Item.Remove("uri");
            Views.Add(new JsonObject{["buffer"]=0,["byteOffset"]=Append(Combined,Bytes),["byteLength"]=Bytes.Length});
        }
        if(Views.Count>0&&Model["bufferViews"]==null){Model["bufferViews"]=Views;}
        if(Combined.Length>0){Model["buffers"]=new JsonArray(new JsonObject{["byteLength"]=Combined.Length});}
        return new AssetGltf(Model,Combined.ToArray());

        void Remap(JsonObject View){
            var Index=(int)View["buffer"]!;
            View["byteOffset"]=checked(Offsets[Index]+((int?)View["byteOffset"]??0));
            View["buffer"]=0;
        }
    }

    private static byte[] ReadResource(string PathName,string UriText){
        if(UriText.StartsWith("data:",StringComparison.OrdinalIgnoreCase)){
            var Comma=UriText.IndexOf(',');
            if(Comma<0||!UriText.AsSpan(0,Comma).EndsWith(";base64",StringComparison.OrdinalIgnoreCase)||UriText.Length-Comma>(long)MaxSize*4/3+5){
                throw new InvalidDataException(T("対応していないデータ URI です。","Unsupported data URI.","URI de datos no compatible.","不支持的数据 URI。","지원하지 않는 데이터 URI입니다."));
            }
            return Convert.FromBase64String(UriText[(Comma+1)..]);
        }
        var Relative=Uri.UnescapeDataString(UriText).Replace('\\','/');
        if(Relative.Contains(':')||Relative.Contains('?')||Relative.Contains('#')||
            Relative.Split('/').Any(Part=>Part is "" or "." or "..")){
            throw new InvalidDataException(T("アセットと同じフォルダー以下の相対参照が必要です。 ","A relative reference within the asset's folder is required. ","Se necesita una referencia relativa dentro de la carpeta del recurso. ","必须是素材所在文件夹内的相对引用。 ","에셋 폴더 안의 상대 참조가 필요합니다. ")+UriText);
        }
        var Current=Path.GetDirectoryName(PathName)!;
        foreach(var Part in Relative.Split('/')){
            Current=Path.Combine(Current,Part);
            if(!Path.Exists(Current)){throw new FileNotFoundException(T("外部参照が見つかりません。 ","External reference not found. ","No se encuentra la referencia externa. ","找不到外部引用。 ","외부 참조를 찾을 수 없습니다. ")+UriText);}
            if((File.GetAttributes(Current)&FileAttributes.ReparsePoint)!=0){throw new IOException(T("外部参照にリンクは使用できません。","External references cannot be links.","Las referencias externas no pueden ser enlaces.","外部引用不能使用链接。","외부 참조에는 링크를 사용할 수 없습니다."));}
        }
        if(new FileInfo(Current).Length>MaxSize){throw new InvalidDataException(T("外部リソースが 256 MiB を超えています。","The external resource exceeds 256 MiB.","El recurso externo supera 256 MiB.","外部资源超过 256 MiB。","외부 리소스가 256 MiB를 넘습니다."));}
        return File.ReadAllBytes(Current);
    }

    private static int Append(MemoryStream Output,ReadOnlySpan<byte> Bytes){
        while(Output.Position%4!=0){Output.WriteByte(0);}
        var Offset=checked((int)Output.Position);
        if((long)Offset+Bytes.Length>MaxSize){throw new InvalidDataException(T("結合データが 256 MiB を超えています。","The combined data exceeds 256 MiB.","Los datos combinados superan 256 MiB.","合并后的数据超过 256 MiB。","결합한 데이터가 256 MiB를 넘습니다."));}
        Output.Write(Bytes);
        return Offset;
    }

    internal IEnumerable<ImportedAsset> WriteAssets(string Stage,string Prefix,CancellationToken Token,ImportedAsset[] Extra){
        var Meshes=ArrayOf(Model,"meshes");
        var Nodes=ArrayOf(Model,"nodes");
        var IsBlenderSource=Extra.Any(Item=>Item.BlenderObject!=null);
        var Names=new Dictionary<string,int>(StringComparer.Ordinal);
        long WrittenBytes=0;
        foreach(var (Field,Kind) in new[]{("meshes","メッシュ"),("skins","スキン"),("animations","アニメーション"),
            ("materials","マテリアル"),("textures","テクスチャ"),("images","画像")}){
            var Data=ArrayOf(Model,Field);
            for(var Index=0;Index<Data.Count;Index++){
                Token.ThrowIfCancellationRequested();
                var Item=Data[Index]!.AsObject();
                var Name=(string?)Item["name"]??Kind+" "+(Index+1);
                var Key=Field+":"+Name;
                var Duplicate=Names.GetValueOrDefault(Key);
                Names[Key]=Duplicate+1;
                var Id=GameWorkspace.AssetId(Key+":"+Duplicate);
                if(Field=="meshes"){
                    var Uses=Nodes.Select((Node,NodeIndex)=>(Node,NodeIndex)).Where(Entry=>(int?)Entry.Node?["mesh"]==Index).ToArray();
                    var SkinIndices=Uses.Where(Entry=>Entry.Node!["skin"]!=null).Select(Entry=>(int)Entry.Node!["skin"]!).Distinct().ToArray();
                    if(Uses.Length==0){
                        yield return new(Id,Kind,Name,T("シーン内のノードから参照されていません。","Not referenced by any node in the scene.","Ningún nodo de la escena lo referencia.","场景中没有节点引用它。","씬의 어떤 노드도 참조하지 않습니다."));
                        continue;
                    }
                    if(SkinIndices.Length>1){
                        yield return new(Id,Kind,Name,T("同じメッシュを複数の異なるスキンで使う配置は未対応です。","Using the same mesh with several different skins is not supported.","No se admite usar la misma malla con varios skins distintos.","不支持让同一网格使用多个不同蒙皮的摆放。","같은 메시를 서로 다른 여러 스킨으로 쓰는 배치는 지원하지 않습니다."));
                        continue;
                    }
                    var SelectedNode=IsBlenderSource?Uses[0].NodeIndex:(int?)null;
                    var SkinIndex=IsBlenderSource?(int?)Uses[0].Node!["skin"]??-1:SkinIndices.FirstOrDefault(-1);
                    var PathName=WriteVariant(Id,Index,SkinIndex,SelectedNode);
                    var Detail=((JsonArray?)Item["primitives"])?.Count??0;
                    yield return new(Id,Kind,Name,T($"{Detail} プリミティブ",$"{Detail} primitives",$"{Detail} primitivas",$"{Detail} 个图元",$"프리미티브 {Detail}개")+" · "+(SkinIndex>=0?T("スキンあり","Skinned","Con skin","带蒙皮","스킨 있음"):T("静的メッシュ","Static mesh","Malla estática","静态网格","스태틱 메시")),PathName,SkinIndex>=0);
                }else{
                    var Detail=Field switch{
                        "skins"=>string.Join(", ",ArrayOf(Item,"joints").Select(Joint=>{
                            var JointIndex=(int)Joint!;
                            return (string?)Nodes[JointIndex]?["name"]??"Node "+JointIndex;
                        })),
                        "animations"=>T($"{ArrayOf(Item,"channels").Count} チャンネル",$"{ArrayOf(Item,"channels").Count} channels",$"{ArrayOf(Item,"channels").Count} canales",$"{ArrayOf(Item,"channels").Count} 个通道",$"채널 {ArrayOf(Item,"channels").Count}개"),
                        "textures"=>T($"画像インデックス: {(int?)Item["source"]}",$"Image index: {(int?)Item["source"]}",$"Índice de imagen: {(int?)Item["source"]}",$"图像索引: {(int?)Item["source"]}",$"이미지 인덱스: {(int?)Item["source"]}"),
                        "images"=>(string?)Item["mimeType"]??T("画像","Image","Imagen","图像","이미지"),
                        _=>Item["pbrMetallicRoughness"]?.ToJsonString()??T("glTF マテリアル","glTF material","Material glTF","glTF 材质","glTF 머티리얼")
                    };
                    var ImageIndex=Field=="images"?Index:Field=="textures"?(int?)Item["source"]??-1:-1;
                    yield return new(Id,Kind,Name,Detail,SourceIndex:Index,PreviewImage:this.WriteImage(Stage,ImageIndex));
                }
            }
        }
        var ByObject=Nodes.Select((Node,Index)=>(Id:(string?)Node?["extras"]?["aige_studio_object"],Index,
            Mesh:(int?)Node?["mesh"],Skin:(int?)Node?["skin"]))
            .Where(Entry=>Entry.Id!=null&&Entry.Mesh!=null).ToLookup(Entry=>Entry.Id,StringComparer.Ordinal);
        foreach(var Item in Extra){
            Token.ThrowIfCancellationRequested();
            if(Item.BlenderObject==null){yield return Item;continue;}
            var Matches=ByObject[Item.Id].ToArray();
            if(Matches.Length!=1){
                yield return Item with{Detail=Item.Detail+" · "+T("単体表示用のメッシュなし","No mesh to show on its own","Sin malla para mostrar por separado","没有可单独显示的网格","따로 표시할 메시 없음")};
                continue;
            }
            var Match=Matches[0];
            var PathName=WriteVariant(Item.Id,Match.Mesh!.Value,Match.Skin??-1,Match.Index);
            yield return Item with{AssetPath=PathName,HasSkin=Match.Skin!=null};
        }

        string WriteVariant(string Id,int MeshIndex,int SkinIndex,int? SelectedNode){
            var Single=Model.DeepClone().AsObject();
            var SingleNodes=ArrayOf(Single,"nodes");
            for(var Index=0;Index<SingleNodes.Count;Index++){
                var Node=SingleNodes[Index]!.AsObject();
                if(Node["extras"] is JsonObject Extras){Extras.Remove("aige_studio_object");}
                if((int?)Node["mesh"]==MeshIndex&&(SelectedNode==null||SelectedNode==Index)){
                    Node["mesh"]=0;
                    if(Node["skin"]!=null){Node["skin"]=0;}
                }else{
                    Node.Remove("mesh");
                    Node.Remove("skin");
                    Node.Remove("weights");
                }
            }
            if(SkinIndex>=0){
                Single["skins"]=new JsonArray(ArrayOf(Model,"skins")[SkinIndex]!.DeepClone());
            }else{
                Single.Remove("skins");
                if(SelectedNode is {} LocalNode){
                    var Node=SingleNodes[LocalNode]!.AsObject();
                    foreach(var Key in new[]{"matrix","translation","rotation","scale","children"}){Node.Remove(Key);}
                    Single["nodes"]=new JsonArray(Node.DeepClone());
                    Single["scenes"]=new JsonArray(new JsonObject{["nodes"]=new JsonArray((JsonNode?)JsonValue.Create(0))});
                    Single["scene"]=0;
                    Single.Remove("animations");
                }
            }
            Single["meshes"]=new JsonArray(Meshes[MeshIndex]!.DeepClone());
            if(WrittenBytes+Binary.Length>1024L*1024*1024){
                throw new InvalidDataException(T("子メッシュの生成データが 1 GiB を超えます。元ファイルを分割してください。","The generated child mesh data exceeds 1 GiB. Split the source file.","Los datos de submallas generados superan 1 GiB. Divide el archivo de origen.","生成的子网格数据超过 1 GiB。请拆分源文件。","생성되는 하위 메시 데이터가 1 GiB를 넘습니다. 원본 파일을 나누세요."));
            }
            var FileName=Id+".glb";
            var PathName=Prefix+"/"+FileName;
            var Output=Path.Combine(Stage,FileName);
            this.WriteGlb(Output,Single);
            GameWorkspace.WriteAssetMetadata(Output,PathName);
            WrittenBytes+=new FileInfo(Output).Length;
            return PathName;
        }
    }

    private string? WriteImage(string Stage,int ImageIndex){
        var Images=ArrayOf(Model,"images");
        if(ImageIndex<0||ImageIndex>=Images.Count){return null;}
        var Image=Images[ImageIndex]!;
        var Extension=(string?)Image["mimeType"] switch{"image/png"=>".png","image/jpeg"=>".jpg",_=>null};
        if(Extension==null||(int?)Image["bufferView"] is not {} ViewIndex){return null;}
        var FileName="preview-"+ImageIndex+Extension;
        var Output=Path.Combine(Stage,FileName);
        if(!File.Exists(Output)){
            var View=ArrayOf(Model,"bufferViews")[ViewIndex]!;
            using var FileStream=File.Create(Output);
            FileStream.Write(Binary.AsSpan((int?)View["byteOffset"]??0,(int)View["byteLength"]!));
        }
        return FileName;
    }

    internal void WriteMaterialVariant(string Output,int Index){
        if(Index<0||Index>=ArrayOf(Model,"materials").Count){throw new InvalidDataException(T("マテリアルが見つかりません。","Material not found.","No se encuentra el material.","找不到材质。","머티리얼을 찾을 수 없습니다."));}
        foreach(var Mesh in ArrayOf(Model,"meshes").OfType<JsonObject>()){
            foreach(var Primitive in ArrayOf(Mesh,"primitives").OfType<JsonObject>()){Primitive["material"]=Index;}
        }
        this.WriteGlb(Output,Model);
    }

    internal bool AnimatesMesh(string Name){
        var Clips=ArrayOf(Model,"animations").OfType<JsonObject>().Where(Clip=>(string?)Clip["name"]==Name).ToArray();
        if(Clips.Length!=1){return false;}
        var Skins=ArrayOf(Model,"skins");
        var UsedSkins=ArrayOf(Model,"nodes").OfType<JsonObject>().Where(Node=>Node["mesh"]!=null&&Node["skin"]!=null)
            .Select(Node=>(int)Node["skin"]!).Distinct();
        var Joints=UsedSkins.SelectMany(Index=>ArrayOf(Skins[Index]!.AsObject(),"joints")).Select(Joint=>(int)Joint!).ToHashSet();
        return ArrayOf(Clips[0],"channels").Any(Channel=>(int?)Channel?["target"]?["node"] is int Node&&Joints.Contains(Node));
    }

    private void WriteGlb(string PathName,JsonObject Document){
        var Json=JsonSerializer.SerializeToUtf8Bytes(Document);
        var JsonLength=(Json.Length+3)&~3;
        var BinaryLength=(Binary.Length+3)&~3;
        using var Writer=new BinaryWriter(File.Create(PathName));
        Writer.Write(Magic);
        Writer.Write(2u);
        Writer.Write((uint)(20+JsonLength+(BinaryLength==0?0:8+BinaryLength)));
        Writer.Write((uint)JsonLength);
        Writer.Write(JsonChunk);
        Writer.Write(Json);
        for(var I=Json.Length;I<JsonLength;I++){Writer.Write((byte)' ');}
        if(BinaryLength==0){return;}
        Writer.Write((uint)BinaryLength);
        Writer.Write(BinaryChunk);
        Writer.Write(Binary);
        for(var I=Binary.Length;I<BinaryLength;I++){Writer.Write((byte)0);}
    }

    private static uint Word(byte[] Bytes,int Index)=>BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(Index,4));
}
