using System.Security.Cryptography;
using System.Text;

namespace CSharpGameEngine.Kernels;

/// <summary>計算の中身から決まる名前。中身が同じなら、いつどこで翻訳しても同じになる。</summary>
public static class KernelKey {
    public static string Of(string Text){
        using var Hash=SHA256.Create();
        return string.Concat(Hash.ComputeHash(Encoding.UTF8.GetBytes(Text)).Take(16).Select(static Item=>Item.ToString("x2")));
    }
}
