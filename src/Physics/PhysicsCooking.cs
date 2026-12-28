using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CSharpGameEngine.Runtime.Physics;

public readonly record struct PhysicsCookingInput(
    ReadOnlyMemory<byte> SourceAssetBytes,string AssetGuid,string ImportVersion,
    string Settings,string Scale,string Seed,string CookerVersion,string SchemaVersion,string ScalarVersion);

public static class PhysicsCookingKey {
    public static string Compute(in PhysicsCookingInput Input){
        using IncrementalHash Hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Hash.AppendData(Input.SourceAssetBytes.Span);
        Append(Hash,Input.AssetGuid);
        Append(Hash,Input.ImportVersion);
        Append(Hash,Input.Settings);
        Append(Hash,Input.Scale);
        Append(Hash,Input.Seed);
        Append(Hash,Input.CookerVersion);
        Append(Hash,Input.SchemaVersion);
        Append(Hash,Input.ScalarVersion);
        return Convert.ToHexString(Hash.GetHashAndReset()).ToLowerInvariant();
    }

    public static string GetArtifactDirectory(string RepositoryRoot,string AssetGuid,string Key){
        ArgumentException.ThrowIfNullOrWhiteSpace(RepositoryRoot);
        ValidatePathSegment(AssetGuid,nameof(AssetGuid));
        ArgumentException.ThrowIfNullOrWhiteSpace(Key);
        return Path.Combine(RepositoryRoot,".artifacts","physics",AssetGuid,Key);
    }

    private static void ValidatePathSegment(string Value,string ParameterName){
        ArgumentException.ThrowIfNullOrWhiteSpace(Value,ParameterName);
        if(Value is "." or ".."||Value.IndexOfAny(Path.GetInvalidFileNameChars())>=0
            ||Value.Contains(Path.DirectorySeparatorChar)||Value.Contains(Path.AltDirectorySeparatorChar)){
            throw new ArgumentException("Artifact identity must be one canonical path segment.",ParameterName);
        }
    }

    private static void Append(IncrementalHash Hash,string Value){
        byte[] Bytes=Encoding.UTF8.GetBytes(Value??string.Empty);
        Span<byte> Length=stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(Length,Bytes.Length);
        Hash.AppendData(Length);
        Hash.AppendData(Bytes);
    }
}

public readonly record struct PhysicsCookResult(
    bool Success,bool Reused,string Key,string ArtifactPath,string ManifestPath,string Error);

public static class PhysicsShapeCooker {
    public const string ArtifactFileName="shape.cgephysics";
    public const string ManifestFileName="manifest.json";

    public static PhysicsCookResult Cook(
        string RepositoryRoot,in PhysicsCookingInput Input,PhysicsShapeAsset Asset){
        ArgumentException.ThrowIfNullOrWhiteSpace(RepositoryRoot);
        ArgumentNullException.ThrowIfNull(Asset);
        string Key=PhysicsCookingKey.Compute(Input);
        string FinalDirectory=Path.GetFullPath(PhysicsCookingKey.GetArtifactDirectory(RepositoryRoot,Input.AssetGuid,Key));
        string ArtifactPath=Path.Combine(FinalDirectory,ArtifactFileName);
        string ManifestPath=Path.Combine(FinalDirectory,ManifestFileName);
        if(Directory.Exists(FinalDirectory)){
            return ValidateExisting(FinalDirectory,Input.AssetGuid,Key,Asset.Fingerprint)
                ?new PhysicsCookResult(true,true,Key,ArtifactPath,ManifestPath,string.Empty)
                :new PhysicsCookResult(false,false,Key,ArtifactPath,ManifestPath,
                    "The existing physics artifact does not match its immutable cooking identity.");
        }
        string Parent=Path.GetDirectoryName(FinalDirectory)
            ??throw new InvalidOperationException("Physics artifact directory has no parent.");
        Directory.CreateDirectory(Parent);
        string Temporary=Path.Combine(Parent,$".{Key}.tmp-{Guid.NewGuid():N}");
        try {
            Directory.CreateDirectory(Temporary);
            string TemporaryArtifact=Path.Combine(Temporary,ArtifactFileName);
            using(FileStream Stream=new(TemporaryArtifact,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){
                PhysicsShapeArtifact.Write(Stream,Asset);
                Stream.Flush(true);
            }
            string TemporaryManifest=Path.Combine(Temporary,ManifestFileName);
            WriteManifest(TemporaryManifest,Input.AssetGuid,Key,Asset);
            if(!ValidateExisting(Temporary,Input.AssetGuid,Key,Asset.Fingerprint)){
                return new PhysicsCookResult(false,false,Key,ArtifactPath,ManifestPath,
                    "The staged physics artifact failed canonical validation.");
            }
            try {
                Directory.Move(Temporary,FinalDirectory);
            }
            catch(IOException)when(Directory.Exists(FinalDirectory)){
                return ValidateExisting(FinalDirectory,Input.AssetGuid,Key,Asset.Fingerprint)
                    ?new PhysicsCookResult(true,true,Key,ArtifactPath,ManifestPath,string.Empty)
                    :new PhysicsCookResult(false,false,Key,ArtifactPath,ManifestPath,
                        "A concurrent cook published different content for the same immutable key.");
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
        string DirectoryPath,string AssetGuid,string Key,string ExpectedShapeFingerprint){
        try {
            string ArtifactPath=Path.Combine(DirectoryPath,ArtifactFileName);
            string ManifestPath=Path.Combine(DirectoryPath,ManifestFileName);
            if(!File.Exists(ArtifactPath)||!File.Exists(ManifestPath)){ return false; }
            string[] Entries=Directory.GetFileSystemEntries(DirectoryPath);
            if(Entries.Length!=2
                ||!Entries.Any(Entry=>StringComparer.Ordinal.Equals(Path.GetFileName(Entry),ArtifactFileName))
                ||!Entries.Any(Entry=>StringComparer.Ordinal.Equals(Path.GetFileName(Entry),ManifestFileName))){ return false; }
            if(new FileInfo(ManifestPath).Length>65_536){ return false; }
            using FileStream Artifact=File.OpenRead(ArtifactPath);
            if(!PhysicsShapeArtifact.TryRead(Artifact,out PhysicsShapeAsset? Shape,out _)
                ||Shape is null||!StringComparer.Ordinal.Equals(Shape.Fingerprint,ExpectedShapeFingerprint)){ return false; }
            using JsonDocument Document=JsonDocument.Parse(
                File.ReadAllBytes(ManifestPath),
                new JsonDocumentOptions { AllowTrailingCommas=false,CommentHandling=JsonCommentHandling.Disallow,MaxDepth=16 });
            JsonElement Root=Document.RootElement;
            if(Root.ValueKind!=JsonValueKind.Object||Root.EnumerateObject().Count()!=7){ return false; }
            return ReadString(Root,"assetGuid")==AssetGuid
                &&ReadString(Root,"key")==Key
                &&ReadString(Root,"shapeId")==Shape.Id
                &&ReadString(Root,"shapeKind")==Shape.Kind.ToString()
                &&ReadString(Root,"shapeFingerprint")==ExpectedShapeFingerprint
                &&ReadString(Root,"schema")=="physics-shape-artifact-1"
                &&ReadString(Root,"scalar")==LogicalNumeric.CacheProfileId;
        }
        catch(Exception Exception)when(Exception is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or KeyNotFoundException or InvalidOperationException){
            return false;
        }
    }

    private static void WriteManifest(
        string PathValue,string AssetGuid,string Key,PhysicsShapeAsset Asset){
        using FileStream Stream=new(PathValue,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough);
        using(Utf8JsonWriter Writer=new(Stream,new JsonWriterOptions { Indented=false })){
            Writer.WriteStartObject();
            Writer.WriteString("assetGuid",AssetGuid);
            Writer.WriteString("key",Key);
            Writer.WriteString("shapeId",Asset.Id);
            Writer.WriteString("shapeKind",Asset.Kind.ToString());
            Writer.WriteString("shapeFingerprint",Asset.Fingerprint);
            Writer.WriteString("schema","physics-shape-artifact-1");
            Writer.WriteString("scalar",LogicalNumeric.CacheProfileId);
            Writer.WriteEndObject();
        }
        Stream.Flush(true);
    }

    private static string ReadString(JsonElement Root,string Name)=>
        Root.TryGetProperty(Name,out JsonElement Value)&&Value.ValueKind==JsonValueKind.String
            ?Value.GetString()??throw new InvalidDataException()
            :throw new InvalidDataException();

    private static bool IsDirectChild(string Parent,string Child)=>
        StringComparer.OrdinalIgnoreCase.Equals(
            Path.GetFullPath(Parent).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetDirectoryName(Path.GetFullPath(Child))?.TrimEnd(Path.DirectorySeparatorChar));
}


