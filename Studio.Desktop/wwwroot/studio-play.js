// ブラウザーの中だけでの「実行」。束（.cge/browser-kit）と今のファイルを比べ、変わっていれば別の Worker で作り、ページを開く。
import {projectFolder,readProjectFile} from "./studio-storage.js";

const watched=/\.(cs|json|cgeui|cgeuitheme|cgeasset|cgeplugin|csproj|props|targets)$/iu;
const code=/\.cs$/iu;
const compilers=new Map();
let frame,current;

const hex=async bytes=>Array.from(new Uint8Array(await crypto.subtle.digest("SHA-256",bytes)),n=>n.toString(16).padStart(2,"0")).join("");

async function kitFolder(project){
    try{return await (await (await projectFolder(project)).getDirectoryHandle(".cge")).getDirectoryHandle("browser-kit");}
    catch(error){if(error.name==="NotFoundError")return null;throw error;}
}
async function openKit(project){
    const folder=await kitFolder(project);
    if(!folder)return null;
    let list;
    try{list=await (await folder.getFileHandle("kit.json")).getFile();}
    catch(error){if(error.name==="NotFoundError")return null;throw error;}
    const text=await list.text();
    return {text,stamp:list.lastModified+":"+list.size,index:JSON.parse(text),bin:await (await folder.getFileHandle("kit.bin")).getFile()};
}
/** 束を持つプロジェクトの名前。 */
export async function runnable(){
    const names=[];
    for await(const [name,handle] of (await projectFolder()).entries()){
        if(handle.kind==="directory"&&await kitFolder(name))names.push(name);
    }
    return JSON.stringify(names.sort());
}

/** 束を作った後に変わったファイル。大きさが同じ物だけ、中身の印を比べる。 */
async function changes(project,kit,known){
    const was=new Map(kit.index.Files.map(item=>[item.Path,item]));
    const found={edited:[],added:[],removed:[]};
    async function visit(folder,prefix){
        for await(const [name,handle] of folder.entries()){
            const path=prefix+name;
            if(handle.kind==="directory"){
                if(![".git",".vs",".cge","bin","obj"].includes(name.toLowerCase()))await visit(handle,path+"/");
                continue;
            }
            const old=was.get(path);
            was.delete(path);
            const file=await handle.getFile();
            if(!old){found.added.push(path);continue;}
            if(file.size===old.Length){
                const key=file.lastModified+":"+file.size;
                let mark=known.get(path);
                if(mark?.key!==key)known.set(path,mark={key,hash:await hex(await file.arrayBuffer())});
                if(mark.hash===old.Hash)continue;
            }
            found.edited.push(path);
        }
    }
    await visit(await projectFolder(project),"");
    found.removed=[...was.keys()];
    return found;
}

/** 1 つのプロジェクトのコンパイラー。束が替わったら始め直す。 */
function compilerFor(project,kit){
    const old=compilers.get(project);
    if(old?.stamp===kit.stamp&&!old.dead)return old;
    old?.worker.terminate();
    const worker=new Worker(new URL("./compiler/worker.js",import.meta.url),{type:"module"});
    const waiting=new Map();
    let next=0;
    const made={stamp:kit.stamp,worker,dead:false,known:new Map(),given:new Map(),opened:false,ask(ask,more){
        return new Promise((done,fail)=>{waiting.set(++next,{done,fail});worker.postMessage({id:next,ask,...more});});
    },end(reason){
        made.dead=true;
        worker.terminate();
        for(const {fail} of waiting.values())fail(new Error(reason));
        waiting.clear();
    }};
    worker.onmessage=({data})=>{
        const {done,fail}=waiting.get(data.id);
        waiting.delete(data.id);
        if(data.error)fail(new Error(data.error));else done(data.result);
    };
    worker.onerror=event=>made.end("コンパイラーを始められません。"+(event.message??""));
    made.ready=made.ask("open",{index:kit.text,bin:kit.bin}).then(result=>{made.opened=true;return result;});
    // 待つ人がまだいなくても、未処理の誤りとして出さない。待ったときに同じ誤りが届く。
    made.ready.catch(()=>made.end("コンパイラーを始められません。"));
    compilers.set(project,made);
    return made;
}

/**
 * 今のファイルから、動かす版を用意する。返す state は次のどれか。
 * ready（用意できた）、nokit（束がない）、stale（束を作り直さないと動かせない変更がある）、failed（C# かシーンに誤りがある）。
 */
export async function prepare(project,notify){
    const kit=await openKit(project);
    if(!kit)return JSON.stringify({state:"nokit"});
    const began=performance.now();
    const compiler=compilers.get(project)?.stamp===kit.stamp?compilers.get(project):null;
    const known=(compiler??{known:new Map()}).known;
    const found=await changes(project,kit,known);
    const listed=new Set([...kit.index.Sources,...kit.index.Additional.filter(item=>item.Size>0)].map(item=>item.Name));
    const matters=path=>listed.has("/game/"+path);
    const other=[...found.edited.filter(path=>!matters(path)&&needed(path,kit)),
        ...found.added.filter(path=>needed(path,kit)),...found.removed.filter(path=>needed(path,kit))];
    if(other.length>0)return JSON.stringify({state:"stale",files:other.slice(0,5),count:other.length});
    const edited=found.edited.filter(matters);
    // 前に渡した編集を元に戻したファイルも、渡し直す。
    const again=compiler&&!compiler.dead?[...compiler.given.keys()].filter(path=>!edited.includes(path)):[];
    const run=Date.now().toString(36)+Math.random().toString(36).slice(2,6);
    const plan={run,game:kit.index.Game,kind:"same"};
    const answer={state:"ready",run,kind:"same",baked:[],tookMs:0,openedMs:0};
    if(edited.length>0){
        if(edited.some(path=>!code.test(path)))answer.baked=kit.index.Baked;
        const worker=compilerFor(project,kit);
        if(!worker.opened)notify("opening",edited.length);
        const start=performance.now();
        await worker.ready;
        answer.openedMs=Math.round(performance.now()-start);
        notify("compiling",edited.length);
        const edits=[];
        for(const path of [...edited,...again]){
            const text=await readProjectFile(project,path);
            edits.push(["/game/"+path,text]);
            if(edited.includes(path))worker.given.set(path,true);
        }
        let result;
        try{result=await worker.ask("build",{edits});}
        catch(error){
            // 途中まで替えた状態を使い続けない。
            worker.end("コンパイラーを始め直します。");
            throw error;
        }
        for(const path of again)worker.given.delete(path);
        const errors=result.diagnostics.filter(item=>item.isError);
        if(result.kind==="failed")return JSON.stringify({state:"failed",errors:errors.slice(0,20).map(item=>`${item.path}(${item.line},${item.column}): ${item.message}`),count:errors.length});
        Object.assign(answer,{kind:result.kind,tookMs:result.tookMs,generatedMs:result.generatedMs,emittedMs:result.emittedMs});
        plan.kind=result.kind;
        if(result.kind==="delta"){
            await write(project,"metadata.bin",result.parts[0]);
            await write(project,"code.bin",result.parts[1]);
            await write(project,"symbols.bin",result.parts[2]);
        }
        const whole=result.kind==="full"?result.parts[0]:result.parts[3];
        if(whole){
            plan.assembly=`_framework/${kit.index.Game}.dll`;
            plan.was=await listedHash(kit,plan.assembly);
            plan.hash=mark(await crypto.subtle.digest("SHA-256",whole));
            await write(project,"game.dll",whole);
        }
    }
    await write(project,"run.json",JSON.stringify(plan));
    answer.preparedMs=Math.round(performance.now()-began);
    return JSON.stringify(answer);
}
/** ゲームを作るのに関わるファイルか。説明書などの変更では、束を作り直さない。 */
function needed(path,kit){
    return watched.test(path)&&!/^(game|properties\/launchsettings)\.json$/iu.test(path)||/^(assets|plugins)\//iu.test(path)&&!/^assets\/editor\//iu.test(path);
}
const mark=bytes=>"sha256-"+btoa(String.fromCharCode(...new Uint8Array(bytes)));
async function listedHash(kit,name){
    const entry=kit.index.Pages.find(item=>item.Name==="_framework/dotnet.js");
    const part=kit.bin.slice(entry.At,entry.At+entry.Size);
    const text=await new Response(entry.Packed?part.stream().pipeThrough(new DecompressionStream("gzip")):part.stream()).text();
    const list=JSON.parse(text.slice(text.indexOf("/*json-start*/")+14,text.indexOf("/*json-end*/")));
    return list.resources.assembly.find(item=>"_framework/"+item.name===name).hash;
}
async function write(project,name,content){
    const folder=await (await (await projectFolder(project)).getDirectoryHandle(".cge",{create:true})).getDirectoryHandle("browser-run",{create:true});
    const stream=await (await folder.getFileHandle(name,{create:true})).createWritable();
    await stream.write(content);
    await stream.close();
}

let serving;
/** 束からファイルを配る Service Worker を用意する。 */
async function serve(){
    if(!navigator.serviceWorker)throw new Error("このページではゲームを動かせません。HTTPS か localhost で開いてください。");
    const scope=new URL("./play/",import.meta.url);
    const registration=await navigator.serviceWorker.register(new URL("./studio-play-worker.js",import.meta.url),{scope:scope.pathname,updateViaCache:"none"});
    const coming=registration.installing??registration.waiting;
    if(coming){
        await new Promise((done,fail)=>{
            const look=()=>{
                if(coming.state==="activated")done();
                else if(coming.state==="redundant")fail(new Error("ゲームを配る準備に失敗しました。ページを読み直してください。"));
            };
            coming.addEventListener("statechange",look);
            look();
        });
    }
    return scope;
}

/** 用意した版を、画面の中の枠で動かす。 */
export async function start(project,run,notify){
    stop();
    serving??=serve();
    let scope;
    try{scope=await serving;}catch(error){serving=undefined;throw error;}
    const box=document.createElement("iframe");
    box.title="ゲーム";
    box.allow="autoplay; fullscreen; gamepad";
    box.style.cssText="position:fixed;border:0;background:#171c22;z-index:1000;left:0;top:0;width:0;height:0";
    const listen=event=>{
        if(event.source!==box.contentWindow||event.origin!==location.origin||event.data?.aigeRun!==run)return;
        notify(event.data.kind,event.data.kind==="log"?event.data.text.slice(0,65536):String(event.data.ms??0),Boolean(event.data.stopped));
    };
    addEventListener("message",listen);
    current={box,listen};
    place(...(frame??[0,0,0,0]));
    document.body.append(box);
    box.src=new URL(`${encodeURIComponent(project)}/${run}/`,scope).href;
    box.addEventListener("load",()=>box.focus(),{once:true});
}
/** 枠の場所。単位は CSS の画素。 */
export function place(left,top,width,height){
    frame=[left,top,width,height];
    if(current)Object.assign(current.box.style,{left:left+"px",top:top+"px",width:width+"px",height:height+"px"});
}
export function stop(){
    if(!current)return;
    removeEventListener("message",current.listen);
    current.box.remove();
    current=undefined;
}
/** 時間のかかるコンパイルをやめる。次は最初から用意する。 */
export function cancel(project){
    compilers.get(project)?.end("コンパイルをやめました。");
    compilers.delete(project);
}
