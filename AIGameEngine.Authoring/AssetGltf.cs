using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Contracts;
namespace AIGameEngine.Authoring;
internal sealed partial class AssetGltf(JsonObject Model,byte[]Binary){
    private const uint Magic=0x46546C67,JsonChunk=0x4E4F534A,BinaryChunk=0x004E4942;
    private const int MaxSize=256*1024*1024;
    private static JsonArray ArrayOf(JsonObject Document,string Name)=>Document[Name]as JsonArray??[];
    internal static AssetGltf Read(string PathName){
        if(new FileInfo(PathName).Length>MaxSize){throw new InvalidDataException("モデルが 256 MiB を超えています。");}
        var Data=File.ReadAllBytes(PathName);
        var Extension=Path.GetExtension(PathName);
        var IsVrm=Extension.Equals(".vrm",StringComparison.OrdinalIgnoreCase);
        JsonObject Model;
        byte[]OriginalBinary=[];
        if(IsVrm||Extension.Equals(".glb",StringComparison.OrdinalIgnoreCase)){
            if(Data.Length<20||Word(Data,0)!=Magic||Word(Data,4)!=2||Word(Data,8)!=Data.Length||Word(Data,16)!=JsonChunk){
                throw new InvalidDataException("有効な GLB 2.0 ファイルが必要です。");
            }
            var End=checked(20+(int)Word(Data,12));
            if(End>Data.Length){throw new InvalidDataException("GLB の JSON チャンクが不正です。");}
            Model=JsonNode.Parse(Data.AsSpan(20,End-20))!.AsObject();
            if(End<Data.Length){
                if(Data.Length-End<8||Word(Data,End+4)!=BinaryChunk||Word(Data,End)!=Data.Length-End-8){
                    throw new InvalidDataException("GLB のバイナリチャンクが不正です。");
                }
                OriginalBinary=Data[(End+8)..];
            }
        }else{
            Model=JsonNode.Parse(Data)!.AsObject();
        }
        if((string?)Model["asset"]?["version"]!="2.0"){throw new InvalidDataException("glTF 2.0 のみ読み込めます。");}
        if(IsVrm&&((string?)Model["extensions"]?["VRMC_vrm"]?["specVersion"]!="1.0"||
            !ArrayOf(Model,"extensionsUsed").Any(Name=>(string?)Name=="VRMC_vrm"))){
            throw new InvalidDataException("VRM 1.0 のアバターが必要です。");
        }
        using var Combined=new MemoryStream();
        var Buffers=ArrayOf(Model,"buffers");
        var Offsets=new int[Buffers.Count];
        for(var Index=0;Index<Buffers.Count;Index++){
            var Buffer=Buffers[Index]!.AsObject();
            byte[]Bytes;
            if((string?)Buffer["uri"]is{}Uri){
                Bytes=ReadResource(PathName,Uri);
            }else if(Index==0){
                Bytes=OriginalBinary;
            }else{
                throw new InvalidDataException("バッファーの参照がありません。");
            }
            var Length=(int)Buffer["byteLength"]!;
            if(Length<0||Length>Bytes.Length){throw new InvalidDataException("バッファーの長さが不正です。");}
            Offsets[Index]=Append(Combined,Bytes.AsSpan(0,Length));
        }
        var Views=ArrayOf(Model,"bufferViews");
        foreach(var Item in Views){
            Remap(Item!.AsObject());
            if(Item["extensions"]?["EXT_meshopt_compression"]is JsonObject Compressed){Remap(Compressed);}
        }
        foreach(var Item in ArrayOf(Model,"images").OfType<JsonObject>()){
            if((string?)Item["uri"]is not{}Uri){continue;}
            string?Mime;
            if(Uri.StartsWith("data:image/png;",StringComparison.OrdinalIgnoreCase)||Uri.EndsWith(".png",StringComparison.OrdinalIgnoreCase)){
                Mime="image/png";
            }else if(Uri.StartsWith("data:image/jpeg;",StringComparison.OrdinalIgnoreCase)||Uri.EndsWith(".jpeg",StringComparison.OrdinalIgnoreCase)||
                Uri.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase)){
                Mime="image/jpeg";
            }else{
                Mime=null;
            }
            if(Mime==null){throw new InvalidDataException("埋め込み対象の画像は PNG または JPEG にしてください。 "+Uri);}
            var Bytes=ReadResource(PathName,Uri);
            Item["bufferView"]=Views.Count;
            Item["mimeType"]=Mime;
            Item.Remove("uri");
            Views.Add(new JsonObject{["buffer"]=0,["byteOffset"]=Append(Combined,Bytes),["byteLength"]=Bytes.Length});
        }
        if(Views.Count>0&&Model["bufferViews"]==null){Model["bufferViews"]=Views;}
        if(Combined.Length>0){Model["buffers"]=new JsonArray(new JsonObject{["byteLength"]=Combined.Length});}
        var Asset=new AssetGltf(Model,Combined.ToArray());
        if(!IsVrm&&Model["extensions"]?["VRMC_vrm"]is null){Asset.IncludeUnityAvatar(PathName);}
        return Asset;
        void Remap(JsonObject View){
            var Index=(int)View["buffer"]!;
            View["byteOffset"]=checked(Offsets[Index]+((int?)View["byteOffset"]??0));
            View["buffer"]=0;
        }
    }
    private static byte[]ReadResource(string PathName,string UriText){
        if(UriText.StartsWith("data:",StringComparison.OrdinalIgnoreCase)){
            var Comma=UriText.IndexOf(',');
            if(Comma<0||!UriText.AsSpan(0,Comma).EndsWith(";base64",StringComparison.OrdinalIgnoreCase)||UriText.Length-Comma>(long)MaxSize*4/3+5){
                throw new InvalidDataException("対応していないデータ URI です。");
            }
            return Convert.FromBase64String(UriText[(Comma+1)..]);
        }
        var Relative=Uri.UnescapeDataString(UriText).Replace('\\','/');
        if(Relative.Contains(':')||Relative.Contains('?')||Relative.Contains('#')||
            Relative.Split('/').Any(Part=>Part is""or"."or"..")){
            throw new InvalidDataException("アセットと同じフォルダー以下の相対参照が必要です。 "+UriText);
        }
        var Current=Path.GetDirectoryName(PathName)!;
        foreach(var Part in Relative.Split('/')){
            Current=Path.Combine(Current,Part);
            if(!Path.Exists(Current)){throw new FileNotFoundException("外部参照が見つかりません。 "+UriText);}
            if((File.GetAttributes(Current)&FileAttributes.ReparsePoint)!=0){throw new IOException("外部参照にリンクは使用できません。");}
        }
        if(new FileInfo(Current).Length>MaxSize){throw new InvalidDataException("外部リソースが 256 MiB を超えています。");}
        return File.ReadAllBytes(Current);
    }
    private static int Append(MemoryStream Output,ReadOnlySpan<byte>Bytes){
        while(Output.Position%4!=0){Output.WriteByte(0);}
        var Offset=checked((int)Output.Position);
        if((long)Offset+Bytes.Length>MaxSize){throw new InvalidDataException("結合データが 256 MiB を超えています。");}
        Output.Write(Bytes);
        return Offset;
    }
    internal IEnumerable<ImportedAsset>WriteAssets(string Stage,string Prefix,CancellationToken Token,ImportedAsset[]Extra,AssetSource?Prior){
        var Meshes=ArrayOf(Model,"meshes");
        var Nodes=ArrayOf(Model,"nodes");
        static string?NameOf(JsonNode?Item)=>(string?)Item?["name"];
        var MeshNameCounts=Meshes.Select(NameOf).OfType<string>().CountBy(Name=>Name,StringComparer.Ordinal)
            .ToDictionary(StringComparer.Ordinal);
        var UniqueNodeNames=Nodes.Select(NameOf).OfType<string>().CountBy(Name=>Name,StringComparer.Ordinal)
            .Where(Pair=>Pair.Value==1&&!string.IsNullOrWhiteSpace(Pair.Key)).Select(Pair=>Pair.Key).ToHashSet(StringComparer.Ordinal);
        var PriorMeshes=(Prior?.Children??[]).Where(Child=>Child.Kind=="メッシュ").ToLookup(Child=>Child.Name,StringComparer.Ordinal);
        string?SourceRevision=null;
        var IsBlenderSource=Extra.Any(Item=>Item.BlenderObject!=null);
        var Names=new Dictionary<string,int>(StringComparer.Ordinal);
        long WrittenBytes=0;
        string?MotionPath=null;
        bool PublishHumanoidMotion=ArrayOf(Model,"animations").Count>0&&this.HasHumanoidMapping;
        if(Model["extensions"]?["VRMC_vrm"]is JsonObject Avatar){
            Token.ThrowIfCancellationRequested();
            var Id=GameWorkspace.AssetId("vrm-avatar");
            var Name=(string?)Avatar["meta"]?["name"];
            var PathName=WriteModel(Id,Model);
            string 選んだ値;
            if(string.IsNullOrWhiteSpace(Name)){
                選んだ値="VRM アバター";
            }else{
                選んだ値=Name;
            }
            yield return new(Id,"メッシュ",選んだ値,"VRM 1.0 · アバター全体",PathName,true);
        }else if(this.HasSkinnedMesh&&this.FindAvatarBones()is not null){
            Token.ThrowIfCancellationRequested();
            var Id=GameWorkspace.AssetId("humanoid-avatar");
            yield return new(Id,"メッシュ","人型アバター","アバター全体 · VRM 書き出し候補",WriteModel(Id,Model),true);
        }
        foreach(var(Field,Kind)in new[]{("meshes","メッシュ"),("skins","スキン"),("animations","アニメーション"),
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
                    var PriorWithName=PriorMeshes[Name];
                    if(NameOf(Item)is not{Length:>0}MeshName||MeshNameCounts[MeshName]>1||
                        PriorWithName.Any(Child=>Child.Id!=Id)){
                        var Anchors=Uses.Select(Entry=>NameOf(Entry.Node)).OfType<string>()
                            .Where(UniqueNodeNames.Contains).Order(StringComparer.Ordinal).ToArray();
                        // 識別できない変更は新しい子として提示し、既存配置と同じパスを上書きしない。
                        string Identity;
                        if(Anchors.Length>0){
                            Identity="nodes:"+JsonSerializer.Serialize(new{Name=NameOf(Item),Anchors});
                        }else{
                            Identity="revision:"+(SourceRevision??=Revision())+":"+Index;
                        }
                        Id=GameWorkspace.AssetId("gltf-mesh:"+Identity);
                    }
                    var SkinIndices=Uses.Where(Entry=>Entry.Node!["skin"]!=null).Select(Entry=>(int)Entry.Node!["skin"]!).Distinct().ToArray();
                    if(Uses.Length==0){
                        yield return new(Id,Kind,Name,"シーン内のノードから参照されていません。");
                        continue;
                    }
                    if(SkinIndices.Length>1){
                        yield return new(Id,Kind,Name,"同じメッシュを複数の異なるスキンで使う配置は未対応です。");
                        continue;
                    }
                    int?SelectedNode;
                    if(IsBlenderSource){
                        SelectedNode=Uses[0].NodeIndex;
                    }else{
                        SelectedNode=(int?)null;
                    }
                    int SkinIndex;
                    if(IsBlenderSource){
                        SkinIndex=(int?)Uses[0].Node!["skin"]??-1;
                    }else{
                        SkinIndex=SkinIndices.FirstOrDefault(-1);
                    }
                    var PathName=WriteVariant(Id,Index,SkinIndex,SelectedNode);
                    var Detail=((JsonArray?)Item["primitives"])?.Count??0;
                    string 選んだ値2;
                    if(SkinIndex>=0){
                        選んだ値2="スキンあり";
                    }else{
                        選んだ値2="静的メッシュ";
                    }
                    yield return new(Id,Kind,Name,$"{Detail} プリミティブ · {選んだ値2}",PathName,SkinIndex>=0);
                }else{
                    var Detail=Field switch{
                        "skins"=>string.Join(", ",ArrayOf(Item,"joints").Select(Joint=>{
                            var JointIndex=(int)Joint!;
                            return(string?)Nodes[JointIndex]?["name"]??"Node "+JointIndex;
                        })),
                        "animations"=>$"{ArrayOf(Item,"channels").Count} チャンネル",
                        "textures"=>$"画像インデックス: {(int?)Item["source"]}",
                        "images"=>(string?)Item["mimeType"]??"画像",
                        _=>Item["pbrMetallicRoughness"]?.ToJsonString()??"glTF マテリアル"
                    };
                    int ImageIndex;
                    if(Field=="images"){
                        ImageIndex=Index;
                    }else if(Field=="textures"){
                        ImageIndex=(int?)Item["source"]??-1;
                    }else{
                        ImageIndex=-1;
                    }
                    if(Field=="animations"&&PublishHumanoidMotion){
                        MotionPath??=WriteModel(GameWorkspace.AssetId("humanoid-clips"),Model);
                    }
                    string?前の値=WriteImage(Stage,ImageIndex);
                    string?選んだ値;
                    if(Field=="animations"){
                        選んだ値=MotionPath;
                    }else{
                        選んだ値=null;
                    }
                    yield return new(Id,Kind,Name,Detail,SourceIndex:Index,PreviewImage:前の値,
                        AnimationModelPath:選んだ値);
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
                yield return Item with{Detail=Item.Detail+" · 単体表示用のメッシュなし"};
                continue;
            }
            var Match=Matches[0];
            var PathName=WriteVariant(Item.Id,Match.Mesh!.Value,Match.Skin??-1,Match.Index);
            yield return Item with{AssetPath=PathName,HasSkin=Match.Skin!=null};
        }
        string Revision(){
            using var Hash=SHA256.Create();
            using var Stream=new CryptoStream(System.IO.Stream.Null,Hash,CryptoStreamMode.Write);
            JsonSerializer.Serialize(Stream,Model);
            Stream.Write(Binary);
            Stream.FlushFinalBlock();
            return Convert.ToHexString(Hash.Hash!);
        }
        string WriteVariant(string Id,int MeshIndex,int SkinIndex,int?SelectedNode){
            var Single=Model.DeepClone().AsObject();
            var SingleNodes=ArrayOf(Single,"nodes");
            for(var Index=0;Index<SingleNodes.Count;Index++){
                var Node=SingleNodes[Index]!.AsObject();
                if(Node["extras"]is JsonObject Extras){Extras.Remove("aige_studio_object");}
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
                if(SelectedNode is{}LocalNode){
                    var Node=SingleNodes[LocalNode]!.AsObject();
                    foreach(var Key in new[]{"matrix","translation","rotation","scale","children"}){Node.Remove(Key);}
                    Single["nodes"]=new JsonArray(Node.DeepClone());
                    Single["scenes"]=new JsonArray(new JsonObject{["nodes"]=new JsonArray((JsonNode?)JsonValue.Create(0))});
                    Single["scene"]=0;
                    Single.Remove("animations");
                }
            }
            Single["meshes"]=new JsonArray(Meshes[MeshIndex]!.DeepClone());
            // アバター全体のメタデータと、部品だけを配置する GLB を分ける。
            if(Single["extras"]is JsonObject RootExtras&&RootExtras.Remove(HumanoidBones.UnityGltfExtras)&&RootExtras.Count==0){
                Single.Remove("extras");
            }
            if(Single["extensions"]is JsonObject Extensions&&Extensions.Remove("VRMC_vrm")&&Extensions.Count==0){
                Single.Remove("extensions");
            }
            foreach(var Field in new[]{"extensionsUsed","extensionsRequired"}){
                if(Single[Field]is not JsonArray Items){continue;}
                for(int Index=Items.Count-1;Index>=0;Index--){if((string?)Items[Index]=="VRMC_vrm"){Items.RemoveAt(Index);}}
                if(Items.Count==0){Single.Remove(Field);}
            }
            return WriteModel(Id,Single);
        }
        string WriteModel(string Id,JsonObject Content){
            if(WrittenBytes+Binary.Length>1024L*1024*1024){
                throw new InvalidDataException("子メッシュの生成データが 1 GiB を超えます。元ファイルを分割してください。");
            }
            var FileName=Id+".glb";
            var PathName=Prefix+"/"+FileName;
            var Output=Path.Combine(Stage,FileName);
            WriteGlb(Output,Content);
            GameWorkspace.WriteAssetMetadata(Output,PathName);
            WrittenBytes+=new FileInfo(Output).Length;
            return PathName;
        }
    }
    private string?WriteImage(string Stage,int ImageIndex){
        var Images=ArrayOf(Model,"images");
        if(ImageIndex<0||ImageIndex>=Images.Count){return null;}
        var Image=Images[ImageIndex]!;
        var Extension=(string?)Image["mimeType"]switch{"image/png"=>".png","image/jpeg"=>".jpg",_=>null};
        if(Extension==null||(int?)Image["bufferView"]is not{}ViewIndex){return null;}
        var FileName="preview-"+ImageIndex+Extension;
        var Output=Path.Combine(Stage,FileName);
        if(!File.Exists(Output)){
            var View=ArrayOf(Model,"bufferViews")[ViewIndex]!;
            using var FileStream=File.Create(Output);
            FileStream.Write(Binary.AsSpan((int?)View["byteOffset"]??0,(int)View["byteLength"]!));
        }
        return FileName;
    }
    internal bool UsesMaterial(int Index)=>ArrayOf(Model,"meshes").OfType<JsonObject>()
        .SelectMany(Mesh=>ArrayOf(Mesh,"primitives").OfType<JsonObject>()).All(Primitive=>(int?)Primitive["material"]==Index);
    internal void WriteMaterialVariant(string Output,int Index){
        if(Index<0||Index>=ArrayOf(Model,"materials").Count){throw new InvalidDataException("マテリアルが見つかりません。");}
        foreach(var Mesh in ArrayOf(Model,"meshes").OfType<JsonObject>()){
            foreach(var Primitive in ArrayOf(Mesh,"primitives").OfType<JsonObject>()){Primitive["material"]=Index;}
        }
        WriteGlb(Output,Model);
    }
    internal bool AnimatesMesh(string Name){
        var Clips=ArrayOf(Model,"animations").OfType<JsonObject>().Where(Clip=>(string?)Clip["name"]==Name).ToArray();
        if(Clips.Length!=1){return false;}
        var Skins=ArrayOf(Model,"skins");
        var UsedSkins=ArrayOf(Model,"nodes").OfType<JsonObject>().Where(Node=>Node["mesh"]!=null&&Node["skin"]!=null)
            .Select(Node=>(int)Node["skin"]!).Distinct();
        var Joints=UsedSkins.SelectMany(Index=>ArrayOf(Skins[Index]!.AsObject(),"joints")).Select(Joint=>(int)Joint!).ToHashSet();
        return ArrayOf(Clips[0],"channels").Any(Channel=>(int?)Channel?["target"]?["node"]is int Node&&Joints.Contains(Node));
    }
    internal bool HasHumanoidMapping=>Model["extensions"]?["VRMC_vrm"]?["humanoid"]is JsonObject||this.UnityAvatar is not null||
        HumanoidBones.FindUnrealMannequin(ArrayOf(Model,"nodes").Select(Node=>(string?)Node?["name"]??string.Empty).ToArray())is not null;
    internal bool HasSkinnedMesh=>ArrayOf(Model,"nodes").Any(Node=>Node?["mesh"]is not null&&Node["skin"]is not null);
    internal bool HasAnimation(string Name)=>ArrayOf(Model,"animations").Count(Clip=>(string?)Clip?["name"]==Name)==1;
    private void WriteGlb(string PathName,JsonObject Document){
        var Json=JsonSerializer.SerializeToUtf8Bytes(Document);
        var JsonLength=(Json.Length+3)&~3;
        var BinaryLength=(Binary.Length+3)&~3;
        using var Writer=new BinaryWriter(File.Create(PathName));
        Writer.Write(Magic);
        Writer.Write(2u);
        int 前の値=20+JsonLength;
        int 選んだ値;
        if(BinaryLength==0){
            選んだ値=0;
        }else{
            選んだ値=8+BinaryLength;
        }
        Writer.Write((uint)(前の値+選んだ値));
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
    private static uint Word(byte[]Bytes,int Index)=>BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(Index,4));
}
