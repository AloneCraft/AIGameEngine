using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using AIGameEngine.Engine.Content;
using AIGameEngine.Engine.Content.Models;
using MeshPoint=(float X,float Y,float Z);
namespace AIGameEngine.Cge.Content;
internal static class MeshReplacementVerification{
    internal const string Usage="verify-mesh-replacement <windows-publish-dir> <source-uri> <before-mesh.cgea> <expected-mesh.cgea> <before-source-file> [more-before-source-files...]";
    internal static async Task<int>RunAsync(string[]args,CancellationToken token){
        if(args.Length<6){
            Console.Error.WriteLine(Usage);
            return 2;
        }
        try{
            var root=Path.GetFullPath(args[1]);
            var modelDirectory=Path.Combine(root,"Content","Models");
            var before=ReadMesh(File.ReadAllBytes(args[3]));
            var expected=ReadMesh(File.ReadAllBytes(args[4]));
            var beforeShape=ShapeHash(before);
            var expectedShape=ShapeHash(expected);
            if(beforeShape==expectedShape){throw new InvalidDataException("置換前後の三角形が同一で、形状を区別できません。");}
            var originals=args.Skip(5).ToLookup(path=>new FileInfo(path).Length,path=>{
                using var source=File.OpenRead(path);
                return Convert.ToHexString(SHA256.HashData(source));
            });
            var index=ModelContentIndex.Read(await File.ReadAllBytesAsync(Path.Combine(modelDirectory,"content-index.json"),token));
            var address=index.Resolve(args[2],ContentArtifactKind.Mesh);
            if(!index.TryResolve(address,out var location)){throw new InvalidDataException("対象メッシュの発行先がありません。");}
            var store=new ModelArtifactReader(new PackagedContentStore(modelDirectory),index);
            var indexedMesh=ReadMesh((await store.ReadAsync(location,token)).Span);
            var indexedShape=ShapeHash(indexedMesh);
            var oldFiles=new List<string>();
            var meshCount=0;
            foreach(var file in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)){
                token.ThrowIfCancellationRequested();
                using var input=File.OpenRead(file);
                if(originals.Contains(input.Length)&&originals[input.Length].Contains(Convert.ToHexString(SHA256.HashData(input)))){
                    oldFiles.Add(Path.GetRelativePath(root,file));
                    continue;
                }
                input.Position=0;
                if(!IsMesh(input,file)){continue;}
                meshCount++;
                var mesh=ReadMesh(File.ReadAllBytes(file));
                if(mesh.Indices.Length==before.Indices.Length&&ShapeHash(mesh)==beforeShape){oldFiles.Add(Path.GetRelativePath(root,file));}
            }
            var passed=indexedShape==expectedShape&&oldFiles.Count==0;
            Console.WriteLine(JsonSerializer.Serialize(new{passed,sourceUri=args[2],address=location.ToString(),beforeShape,expectedShape,indexedShape,expectedTriangles=expected.Indices.Length/3,meshCount,oldFiles}));
            if(passed){
                return 0;
            }else{
                return 1;
            }
        }catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException or KeyNotFoundException or ArgumentException){
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
    private static bool IsMesh(Stream stream,string path){
        Span<byte>header=stackalloc byte[8];
        var length=stream.ReadAtLeast(header,header.Length,throwOnEndOfStream:false);
        if(length==header.Length&&header[..4].SequenceEqual("CGEA"u8)){
            return BinaryPrimitives.ReadUInt16LittleEndian(header[6..])==(ushort)ContentArtifactKind.Mesh;
        }
        if(Path.GetExtension(path).Equals(".cgea",StringComparison.OrdinalIgnoreCase)){
            throw new InvalidDataException("CGEA ヘッダーが不正です: "+path);
        }
        return false;
    }
    private static ModelMeshData ReadMesh(ReadOnlySpan<byte>bytes){
        if(!ContentArtifactCodec.TryRead(bytes,out var artifact,out var error)||artifact is null){
            throw new InvalidDataException("メッシュを検証できません: "+error.Message);
        }
        if(artifact.Kind!=ContentArtifactKind.Mesh){throw new InvalidDataException("指定した CGEA はメッシュではありません。");}
        return ModelArtifactCodec.ReadMesh(artifact.Payload.AsSpan());
    }
    // 頂点・三角形・巻き順、材質、名前の変更を受けても、描画に使う局所三角形が同じなら一致する。
    private static string ShapeHash(ModelMeshData mesh){
        if(mesh.Indices.Length==0||mesh.Indices.Length%3!=0){throw new InvalidDataException("三角形の索引が不正です。");}
        var triangles=new(MeshPoint A,MeshPoint B,MeshPoint C)[mesh.Indices.Length/3];
        for(var i=0;i<triangles.Length;i++){
            var a=Point(mesh,mesh.Indices[i*3]);
            var b=Point(mesh,mesh.Indices[i*3+1]);
            var c=Point(mesh,mesh.Indices[i*3+2]);
            if(a.CompareTo(b)>0){(a,b)=(b,a);}
            if(b.CompareTo(c)>0){(b,c)=(c,b);}
            if(a.CompareTo(b)>0){(a,b)=(b,a);}
            triangles[i]=(a,b,c);
        }
        Array.Sort(triangles);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte>bytes=stackalloc byte[36];
        foreach(var triangle in triangles){
            Write(bytes,triangle.A);
            Write(bytes[12..],triangle.B);
            Write(bytes[24..],triangle.C);
            hash.AppendData(bytes);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static MeshPoint Point(ModelMeshData mesh,uint index){
        if(index>=(uint)mesh.Positions.Length){throw new InvalidDataException("三角形の頂点索引が範囲外です。");}
        var v=mesh.Positions[(int)index];
        if(!float.IsFinite(v.X)||!float.IsFinite(v.Y)||!float.IsFinite(v.Z)){throw new InvalidDataException("メッシュの頂点座標は有限値が必要です。");}
        float 選んだ値;
        if(v.X==0){
            選んだ値=0;
        }else{
            選んだ値=v.X;
        }
        float 選んだ値2;
        if(v.Y==0){
            選んだ値2=0;
        }else{
            選んだ値2=v.Y;
        }
        float 選んだ値3;
        if(v.Z==0){
            選んだ値3=0;
        }else{
            選んだ値3=v.Z;
        }
        return(選んだ値,選んだ値2,選んだ値3);
    }
    private static void Write(Span<byte>bytes,MeshPoint point){
        BinaryPrimitives.WriteSingleLittleEndian(bytes,point.X);
        BinaryPrimitives.WriteSingleLittleEndian(bytes[4..],point.Y);
        BinaryPrimitives.WriteSingleLittleEndian(bytes[8..],point.Z);
    }
}
