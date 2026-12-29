// ゲームのコンパイラーを、画面とは別の Worker で動かす。頼みは { id, ask, … }、返事は { id, result } か { id, error }。
import {dotnet} from "./_framework/dotnet.js";

let compiler;

async function start(){
    const runtime=await dotnet.create();
    compiler=(await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName)).AIGameEngine.Compiler.BrowserCompiler;
}

/** 束の中の 1 つのファイルを、縮めていない形で読む。 */
async function unpack(bin,entry){
    const part=bin.slice(entry.At,entry.At+entry.Size);
    const body=entry.Packed?part.stream().pipeThrough(new DecompressionStream("gzip")):part.stream();
    return new Uint8Array(await new Response(body).arrayBuffer());
}

const work={
    /** 束を開く。終わると、違いだけを作れる。 */
    async open({index,bin}){
        const began=performance.now();
        await start();
        const kit=JSON.parse(index);
        const game=kit.Pages.find(entry=>entry.Name===`_framework/${kit.Game}.dll`);
        for(const entry of [...kit.References,...kit.Generators,...kit.Settings,...kit.Sources,...kit.Additional]){
            if(entry.Size>0)compiler.Put(entry.Name,await unpack(bin,entry));
        }
        const loaded=performance.now();
        compiler.Open(index,await unpack(bin,game));
        return {loadedMs:Math.round(loaded-began),openedMs:Math.round(performance.now()-loaded),memory:compiler.Memory()};
    },
    /** 編集した文字 [[名前, 文字], …] を渡して作る。 */
    async build({edits}){
        const began=performance.now();
        for(const [path,text] of edits)compiler.Edit(path,text);
        const result=JSON.parse(await compiler.Build());
        const parts=[];
        if(result.kind!=="failed")for(let index=0;index<compiler.Count();index++)parts.push(compiler.Part(index));
        return {...result,parts,tookMs:Math.round(performance.now()-began),memory:compiler.Memory()};
    },
};

// 前の頼みが終わってから、次を始める。
let last=Promise.resolve();
onmessage=({data})=>{
    last=last.then(async()=>{
        try{postMessage({id:data.id,result:await work[data.ask](data)});}
        catch(error){postMessage({id:data.id,error:String(error?.stack??error)});}
    });
};
