using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace AIGameEngine.Runtime.Physics;

public static class PrefractureArtifactCooker {
    public const string ArtifactFileName="fracture.cgefracture";
    public const string ManifestFileName="manifest.json";

    public static PhysicsCookResult Cook(
        string RepositoryRoot,in PhysicsCookingInput Input,PrefractureAsset Asset){
        ArgumentException.ThrowIfNullOrWhiteSpace(RepositoryRoot);
        ArgumentNullException.ThrowIfNull(Asset);
        if(!Asset.IsCanonicalArtifact()){
            throw new ArgumentException("Prefracture asset is not canonical.",nameof(Asset));
        }
        string Key=PhysicsCookingKey.Compute(Input);
        string FinalDirectory=Path.GetFullPath(
            PhysicsCookingKey.GetArtifactDirectory(RepositoryRoot,Input.AssetGuid,Key));
        string ArtifactPath=Path.Combine(FinalDirectory,ArtifactFileName);
        string ManifestPath=Path.Combine(FinalDirectory,ManifestFileName);
        if(Directory.Exists(FinalDirectory)){
            return ValidateExisting(FinalDirectory,Input.AssetGuid,Key,Asset)
                ?new PhysicsCookResult(true,true,Key,ArtifactPath,ManifestPath,string.Empty)
                :new PhysicsCookResult(false,false,Key,ArtifactPath,ManifestPath,
                    "The existing prefracture artifact does not match its immutable cooking identity.");
        }
        string Parent=Path.GetDirectoryName(FinalDirectory)
            ??throw new InvalidOperationException("Prefracture artifact directory has no parent.");
        Directory.CreateDirectory(Parent);
        string Temporary=Path.Combine(Parent,$".{Key}.tmp-{Guid.NewGuid():N}");
        try {
            Directory.CreateDirectory(Temporary);
            string TemporaryArtifact=Path.Combine(Temporary,ArtifactFileName);
            using(FileStream Stream=new(
                TemporaryArtifact,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){
                PrefractureArtifact.Write(Stream,Asset);
                Stream.Flush(true);
            }
            string ArtifactHash=ComputeFileHash(TemporaryArtifact);
            WriteManifest(
                Path.Combine(Temporary,ManifestFileName),Input.AssetGuid,Key,ArtifactHash,Asset);
            if(!ValidateExisting(Temporary,Input.AssetGuid,Key,Asset)){
                return new PhysicsCookResult(false,false,Key,ArtifactPath,ManifestPath,
                    "The staged prefracture artifact failed canonical validation.");
            }
            try { Directory.Move(Temporary,FinalDirectory); }
            catch(IOException)when(Directory.Exists(FinalDirectory)){
                return ValidateExisting(FinalDirectory,Input.AssetGuid,Key,Asset)
                    ?new PhysicsCookResult(true,true,Key,ArtifactPath,ManifestPath,string.Empty)
                    :new PhysicsCookResult(false,false,Key,ArtifactPath,ManifestPath,
                        "A concurrent prefracture cook published different content for the same immutable key.");
            }
            return new PhysicsCookResult(true,false,Key,ArtifactPath,ManifestPath,string.Empty);
        }
        catch(Exception Exception)when(Exception is IOException or UnauthorizedAccessException or InvalidDataException){
            return new PhysicsCookResult(false,false,Key,ArtifactPath,ManifestPath,Exception.Message);
        }
        finally {
            if(Directory.Exists(Temporary)&&IsDirectChild(Parent,Temporary)){ Directory.Delete(Temporary,true); }
        }
    }

    public static bool ValidateExisting(
        string DirectoryPath,string AssetGuid,string Key,PrefractureAsset Expected){
        try {
            string ArtifactPath=Path.Combine(DirectoryPath,ArtifactFileName);
            string ManifestPath=Path.Combine(DirectoryPath,ManifestFileName);
            string[]Entries=Directory.GetFileSystemEntries(DirectoryPath);
            if(Entries.Length!=2||!File.Exists(ArtifactPath)||!File.Exists(ManifestPath)
                ||new FileInfo(ManifestPath).Length>65_536){ return false; }
            using FileStream ArtifactStream=File.OpenRead(ArtifactPath);
            if(!PrefractureArtifact.TryRead(ArtifactStream,out PrefractureAsset? Actual,out _)
                ||Actual is null||Actual.SourceHash!=Expected.SourceHash||Actual.Seed!=Expected.Seed
                ||Actual.Fragments.Count!=Expected.Fragments.Count||Actual.Bonds.Count!=Expected.Bonds.Count
                ||Actual.ClusterLevelCount!=Expected.ClusterLevelCount){
                return false;
            }
            for(int Index=0;Index<Actual.CollisionShapes.Count;Index++){
                if(Actual.Fragments[Index]!=Expected.Fragments[Index]
                    ||Actual.CollisionShapes[Index].Fingerprint!=Expected.CollisionShapes[Index].Fingerprint){ return false; }
            }
            if(!Actual.Bonds.SequenceEqual(Expected.Bonds)){ return false; }
            using JsonDocument Document=JsonDocument.Parse(
                File.ReadAllBytes(ManifestPath),
                new JsonDocumentOptions { AllowTrailingCommas=false,CommentHandling=JsonCommentHandling.Disallow,MaxDepth=16 });
            JsonElement Root=Document.RootElement;
            if(Root.ValueKind!=JsonValueKind.Object||Root.EnumerateObject().Count()!=9){ return false; }
            return ReadString(Root,"assetGuid")==AssetGuid
                &&ReadString(Root,"key")==Key
                &&ReadString(Root,"sourceHash")==Expected.SourceHash
                &&ReadInt32(Root,"seed")==Expected.Seed
                &&ReadInt32(Root,"fragmentCount")==Expected.Fragments.Count
                &&ReadInt32(Root,"bondCount")==Expected.Bonds.Count
                &&ReadString(Root,"artifactHash")==ComputeFileHash(ArtifactPath)
                &&ReadString(Root,"schema")==$"prefracture-artifact-{PrefractureArtifact.Version}"
                &&ReadString(Root,"scalar")==LogicalNumeric.CacheProfileId;
        }
        catch(Exception Exception)when(Exception is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException){
            return false;
        }
    }

    private static void WriteManifest(
        string PathValue,string AssetGuid,string Key,string ArtifactHash,PrefractureAsset Asset){
        using FileStream Stream=new(
            PathValue,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough);
        using(Utf8JsonWriter Writer=new(Stream,new JsonWriterOptions { Indented=false })){
            Writer.WriteStartObject();
            Writer.WriteString("assetGuid",AssetGuid);
            Writer.WriteString("key",Key);
            Writer.WriteString("sourceHash",Asset.SourceHash);
            Writer.WriteNumber("seed",Asset.Seed);
            Writer.WriteNumber("fragmentCount",Asset.Fragments.Count);
            Writer.WriteNumber("bondCount",Asset.Bonds.Count);
            Writer.WriteString("artifactHash",ArtifactHash);
            Writer.WriteString("schema",$"prefracture-artifact-{PrefractureArtifact.Version}");
            Writer.WriteString("scalar",LogicalNumeric.CacheProfileId);
            Writer.WriteEndObject();
        }
        Stream.Flush(true);
    }

    private static string ComputeFileHash(string PathValue){
        using FileStream Stream=File.OpenRead(PathValue);
        return Convert.ToHexString(SHA256.HashData(Stream)).ToLowerInvariant();
    }

    private static string ReadString(JsonElement Root,string Name)=>
        Root.TryGetProperty(Name,out JsonElement Value)&&Value.ValueKind==JsonValueKind.String
            ?Value.GetString()??throw new InvalidDataException()
            :throw new InvalidDataException();

    private static int ReadInt32(JsonElement Root,string Name)=>
        Root.TryGetProperty(Name,out JsonElement Value)&&Value.TryGetInt32(out int Result)
            ?Result:throw new InvalidDataException();

    private static bool IsDirectChild(string Parent,string Child)=>
        StringComparer.OrdinalIgnoreCase.Equals(
            Path.GetFullPath(Parent).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetDirectoryName(Path.GetFullPath(Child))?.TrimEnd(Path.DirectorySeparatorChar));
}

