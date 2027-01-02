// 「実行」のページへ、ブラウザーの作業フォルダーの中の束からファイルを配る。外のサーバーは使わない。
// 住所は play/<プロジェクト>/<実行の番号>/<ファイル>。番号を変えると、前の版の記憶が混ざらない。
const types={html:"text/html; charset=utf-8",js:"text/javascript",json:"application/json",wasm:"application/wasm",wgsl:"text/plain; charset=utf-8"};
const scope=new URL(self.registration.scope).pathname;
let opened;

self.addEventListener("install",()=>self.skipWaiting());
self.addEventListener("activate",event=>event.waitUntil(self.clients.claim()));
self.addEventListener("fetch",event=>{
    const url=new URL(event.request.url);
    if(url.origin!==location.origin||!url.pathname.startsWith(scope))return;
    event.respondWith(serve(url).catch(error=>new Response(String(error?.message??error),{status:500,headers:{"Content-Type":"text/plain; charset=utf-8"}})));
});

async function folder(project,name){
    let at=await navigator.storage.getDirectory();
    for(const part of ["aigameengine-studio",project,".cge",name])at=await at.getDirectoryHandle(part);
    return at;
}
const file=async(at,name)=>(await at.getFileHandle(name)).getFile();

/** 束の目次と、この実行で替える物。続けて読むので覚えておく。 */
async function open(project,run){
    const key=project+"/"+run;
    if(opened?.key!==key)opened={key,ready:load(project,run)};
    try{return await opened.ready;}
    catch(error){opened=undefined;throw error;}
}
async function load(project,run){
    const kit=await folder(project,"browser-kit");
    const index=JSON.parse(await (await file(kit,"kit.json")).text());
    const made=await folder(project,"browser-run");
    const plan=JSON.parse(await (await file(made,"run.json")).text());
    if(plan.run!==run)throw new Error("この実行は、もう終わっています。Studio でもう一度「実行」を押してください。");
    return {plan,made,bin:await file(kit,"kit.bin"),pages:new Map(index.Pages.map(entry=>[entry.Name,entry]))};
}
function body({bin},entry){
    const part=bin.slice(entry.At,entry.At+entry.Size);
    return entry.Packed?part.stream().pipeThrough(new DecompressionStream("gzip")):part.stream();
}

async function serve(url){
    const [project,run,...rest]=url.pathname.slice(scope.length).split("/").map(decodeURIComponent);
    const name=rest.join("/")||"index.html";
    const kit=await open(project,run);
    const headers={"Content-Type":types[name.split(".").at(-1)]??"application/octet-stream","Cache-Control":"no-store"};
    if(name.startsWith("aige-run/"))return new Response(await file(kit.made,name.slice(9)),{headers});
    const entry=kit.pages.get(name);
    if(!entry)return new Response("ファイルがありません。",{status:404,headers:{"Content-Type":"text/plain; charset=utf-8"}});
    if(name==="index.html"){
        const page=await new Response(body(kit,entry)).text();
        // ゲームより先に動かす。
        const at=page.indexOf("<script");
        const live=`<script>(${begin})(${JSON.stringify(kit.plan).replaceAll("<","\\u003c")});</script>`;
        return new Response(page.slice(0,at<0?page.length:at)+live+page.slice(at<0?page.length:at),{headers});
    }
    if(kit.plan.assembly){
        if(name===kit.plan.assembly)return new Response(await file(kit.made,"game.dll"),{headers});
        if(name==="_framework/dotnet.js"){
            // 読み込む側は、dll の中身をこの一覧の印と比べる。一覧は JSON として読む。印の「+」は \u002B とも書けるので、文字のまま探すと見つからないことがある。
            const start=await new Response(body(kit,entry)).text(),mark="/*json-start*/";
            const from=start.indexOf(mark)+mark.length,to=start.indexOf("/*json-end*/"),list=JSON.parse(start.slice(from,to));
            const game=list.resources.assembly.find(item=>"_framework/"+item.name===kit.plan.assembly);
            if(!game)throw new Error("束の一覧に、ゲームの dll がありません。");
            game.hash=kit.plan.hash;
            return new Response(start.slice(0,from)+JSON.stringify(list)+start.slice(to),{headers});
        }
    }
    return new Response(body(kit,entry),{headers});
}

/** ゲームのページの中で、最初に動く。違いを当てる準備と、誤りを Studio へ知らせること。文字にして埋め込むので、外の物を使わない。 */
function begin(plan){
    const tell=(kind,more)=>parent.postMessage({aigeRun:plan.run,kind,...more},location.origin);
    const text=part=>part?.stack?(part.stack.includes(part.message)?part.stack:String(part)+"\n"+part.stack):String(part);
    const print=console.error;
    // 例外が付いていれば、ゲームが止まった。文だけなら、動いているゲームが書いた注意。
    console.error=(...parts)=>{print(...parts);tell("log",{stopped:parts.some(part=>part?.stack),text:parts.map(text).join(" ")});};
    // ファイルを読めなかった知らせは、その script にだけ届く。途中で受け取らないと、読み込み中のまま止まって見える。
    addEventListener("error",event=>tell("log",{stopped:true,text:event.target===window?text(event.error??event.message):"ゲームのファイルを読めませんでした。"+(event.target.src??"")}),true);
    addEventListener("unhandledrejection",event=>tell("log",{stopped:true,text:text(event.reason)}));
    globalThis.aigeLive={async prepare(runtime){
        if(plan.kind!=="delta")return;
        const read=async name=>new Uint8Array(await (await fetch("./aige-run/"+name)).arrayBuffer());
        const [metadata,code,symbols]=await Promise.all(["metadata.bin","code.bin","symbols.bin"].map(read));
        const patch=(await runtime.getAssemblyExports("AIGameEngine.LiveUpdate.dll")).AIGameEngine.LiveUpdate.GamePatch;
        patch.Apply(plan.game,metadata,code,symbols);
    }};
    // 最初の絵が出たことを知らせる。ゲームのページは、出たら案内の文字を消す。
    const watch=()=>{
        const output=document.querySelector("output");
        if(output&&output.textContent==="")tell("shown",{ms:Math.round(performance.now())});
        else requestAnimationFrame(watch);
    };
    addEventListener("DOMContentLoaded",()=>requestAnimationFrame(watch));
}
