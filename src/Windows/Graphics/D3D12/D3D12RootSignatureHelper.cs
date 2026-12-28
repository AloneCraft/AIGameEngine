using System.Text;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;

namespace AIGameEngine.Graphics.D3D12;

/// <summary>
/// D3D12 ルートシグネチャのシリアライズと生成を一本化する共通ヘルパー。
/// 失敗時に必ず <c>ErrorBlob</c> の診断文を展開して <see cref="D3D12Exception"/> へ引き渡す。
/// </summary>
internal static unsafe class D3D12RootSignatureHelper {
    public static ID3D12RootSignature*Create(ID3D12Device*Device,in D3D12_ROOT_SIGNATURE_DESC Desc,string Context){
        ID3DBlob*SignatureBlob=null;
        ID3DBlob*ErrorBlob=null;
        try {
            var LocalDesc=Desc;
            HRESULT Hr=D3D12SerializeRootSignature(&LocalDesc,D3D_ROOT_SIGNATURE_VERSION_1,&SignatureBlob,&ErrorBlob);
            if(Hr.FAILED){
                var ErrorText=ExtractBlobText(ErrorBlob);
                throw new D3D12Exception("D3D12SerializeRootSignature",Hr.Value,$"serializing the {Context}",ErrorText);
            }
            ID3D12RootSignature*Result;
            D3D12Diagnostics.EnsureSuccess(
                Device->CreateRootSignature(0,SignatureBlob->GetBufferPointer(),SignatureBlob->GetBufferSize(),__uuidof<ID3D12RootSignature>(),(void**)&Result),
                "ID3D12Device::CreateRootSignature",
                $"creating the {Context}");
            return Result;
        } finally {
            if(SignatureBlob!=null){ _=SignatureBlob->Release(); }
            if(ErrorBlob!=null){ _=ErrorBlob->Release(); }
        }
    }

    private static string ExtractBlobText(ID3DBlob*Blob){
        if(Blob==null){
            return "(no error blob)";
        }
        var Length=(int)Blob->GetBufferSize();
        if(Length<=0){
            return "(empty error blob)";
        }
        var Bytes=new ReadOnlySpan<byte>(Blob->GetBufferPointer(),Length);
        var Text=Encoding.UTF8.GetString(Bytes).TrimEnd('\0','\r','\n',' ');
        if(Text.Length==0){
            return "(empty error blob)";
        }
        return Text;
    }
}
