using System.IO.Compression;
using CSharpGameEngine.Content;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.ContentCompiler;

internal static class PortableModelArchive {
    internal const string Usage="pack-models <compiled-model-directory> <archive.zip>";

    internal static async Task<int> RunAsync(string[] arguments,CancellationToken token){
        if(arguments.Length!=3){Console.Error.WriteLine(Usage);return 2;}
        var directory=Path.GetFullPath(arguments[1]);
        var output=Path.GetFullPath(arguments[2]);
        var temporary=output+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            var indexPath=Path.Combine(directory,"content-index.json");
            if(new FileInfo(indexPath).Length>16*1024*1024){throw new InvalidDataException("Model index exceeds its size limit.");}
            var indexBytes=await File.ReadAllBytesAsync(indexPath,token);
            var index=ModelContentIndex.Read(indexBytes);
            var source=new PackagedContentStore(directory);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            using(var archive=ZipFile.Open(temporary,ZipArchiveMode.Create)){
                await WriteEntry(archive,"content-index.json",indexBytes,token);
                foreach(var address in index.Entries.Select(entry=>Hash256.Parse(entry.Address)).Distinct().Order()){
                    var relative=Path.GetRelativePath(directory,ShippingContentPackage.GetArtifactPath(directory,address)).Replace('\\','/');
                    await WriteEntry(archive,relative,await source.ReadAsync(address,token),token);
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary,output,true);
            return 0;
        }catch(Exception error)when(error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OperationCanceledException){
            Console.Error.WriteLine(error.Message);
            return 1;
        }finally{
            if(File.Exists(temporary)){File.Delete(temporary);}
        }
    }

    private static async Task WriteEntry(ZipArchive archive,string path,ReadOnlyMemory<byte> content,CancellationToken token){
        var entry=archive.CreateEntry(path,CompressionLevel.Optimal);
        entry.LastWriteTime=new DateTimeOffset(1980,1,1,0,0,0,TimeSpan.Zero);
        using var stream=entry.Open();
        await stream.WriteAsync(content,token);
    }
}
