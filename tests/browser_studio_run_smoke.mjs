// ブラウザー版 Studio の「実行」を、画面の操作で通す。
// 開く → 実行 → シーンを変えて実行 → C# を変えて実行 → 誤りのある C# → 組み込めない変更 → 束のないプロジェクト。
// ゲームは、束（dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness browser-kit ゲーム名）を作ったフォルダーを渡す。フォルダーの中は読むだけ。
import {spawn} from "node:child_process";
import {createServer} from "node:http";
import {mkdtemp,mkdir,readFile,rm,stat,writeFile} from "node:fs/promises";
import {createReadStream} from "node:fs";
import path from "node:path";
import {setTimeout as delay} from "node:timers/promises";

const [rootArg,gameArg,browserExe,evidenceArg,changesArg]=process.argv.slice(2);
if(!changesArg)throw Error("使い方: node browser_studio_run_smoke.mjs <発行した Studio の wwwroot> <束を作ったゲームのフォルダー> <Chromium の実行ファイル> <記録を置くフォルダー> <変更の JSON>");
// 変更の JSON: { "scene": {path,from,to,moves:[右,上,前]}, "code": {path,from,to,says}, "whole": {path,from,to} }。どれも、文字の最初の 1 か所を置き換える。
const root=path.resolve(rootArg),game=path.resolve(gameArg),evidence=path.resolve(evidenceArg),project=path.basename(game);
const changes=JSON.parse(await readFile(changesArg,"utf8"));
await mkdir(evidence,{recursive:true});
const profile=await mkdtemp(path.join(evidence,"edge-"));
const mime={".html":"text/html",".css":"text/css",".js":"text/javascript",".json":"application/json",".wasm":"application/wasm",".svg":"image/svg+xml",".woff2":"font/woff2"};
const requested=[];
const server=createServer(async(request,response)=>{
    const name=decodeURIComponent(new URL(request.url,"http://localhost").pathname);
    requested.push(name);
    try{
        let file=path.resolve(root,"."+name);
        if((await stat(file)).isDirectory())file=path.join(file,"index.html");
        if(!file.startsWith(root+path.sep)||!(await stat(file)).isFile())throw Error();
        response.setHeader("Content-Type",mime[path.extname(file)]??"application/octet-stream");
        createReadStream(file).on("error",()=>response.destroy()).pipe(response);
    }catch{response.writeHead(404).end();}
});
await new Promise(done=>server.listen(0,"127.0.0.1",done));
const origin="http://127.0.0.1:"+server.address().port;
const child=spawn(browserExe,["--headless=new","--no-first-run","--disable-extensions","--disable-background-networking","--disable-sync","--mute-audio",
    "--remote-debugging-port=0","--enable-unsafe-webgpu","--enable-unsafe-swiftshader","--use-webgpu-adapter=swiftshader","--use-gpu-in-tests",
    "--user-data-dir="+profile,"about:blank"],{stdio:"ignore",windowsHide:true});
let socket,failed;
const result={steps:[]};
try{
    let port;
    for(let i=0;i<150&&!port;i++){
        try{port=(await readFile(path.join(profile,"DevToolsActivePort"),"utf8")).split(/\r?\n/)[0];}catch{await delay(200);}
    }
    const pages=await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    socket=new WebSocket(pages.find(page=>page.type==="page").webSocketDebuggerUrl);
    await new Promise((ok,fail)=>{socket.onopen=ok;socket.onerror=fail;});
    let serial=0,chooser;
    const replies=new Map(),errors=[],lines=[];
    const send=(method,params={})=>new Promise((ok,fail)=>{replies.set(++serial,{ok,fail});socket.send(JSON.stringify({id:serial,method,params}));});
    socket.onmessage=({data})=>{
        const message=JSON.parse(data);
        if(message.id){
            const reply=replies.get(message.id);
            replies.delete(message.id);
            if(message.error)reply.fail(Error(message.error.message));else reply.ok(message.result);
        }else if(message.method==="Runtime.exceptionThrown")errors.push(message.params.exceptionDetails.exception?.description??message.params.exceptionDetails.text);
        else if(message.method==="Runtime.consoleAPICalled")lines.push(message.params.type+": "+message.params.args.map(item=>item.value??item.description).join(" "));
        else if(message.method==="Page.fileChooserOpened")chooser?.(message.params);
    };
    async function read(expression){
        const answer=await send("Runtime.evaluate",{expression,awaitPromise:true,returnByValue:true});
        if(answer.exceptionDetails)throw Error(answer.exceptionDetails.exception?.description??answer.exceptionDetails.text);
        return answer.result.value;
    }
    async function until(what,seconds,look){
        for(const end=Date.now()+seconds*1000;Date.now()<end;await delay(250)){
            const found=await look();
            if(found)return found;
        }
        throw Error(what+"を待つ間に時間切れになりました。");
    }
    async function picture(name){
        const image=await send("Page.captureScreenshot",{format:"png"});
        await writeFile(path.join(evidence,name+".png"),Buffer.from(image.data,"base64"));
    }
    failed=()=>picture("失敗");
    await send("Page.enable");
    await send("Runtime.enable");
    await send("Emulation.setDeviceMetricsOverride",{width:1280,height:800,deviceScaleFactor:1,mobile:false});
    // ゲームが GPU へ渡した、物の場所を覚える。
    await send("Page.addScriptToEvaluateOnNewDocument",{source:`
        if(typeof GPUQueue!=="undefined"){
            window.smokeObjects={};
            const write=GPUQueue.prototype.writeBuffer;
            GPUQueue.prototype.writeBuffer=function(buffer,offset,data,...rest){
                if(buffer.label?.startsWith("aige-object-")&&data.length>=16)smokeObjects[buffer.label]=Array.from(data.subarray(12,15));
                return write.call(this,buffer,offset,data,...rest);
            };
        }`});
    await send("Page.navigate",{url:origin+"/"});
    await until("Studio の起動",180,()=>read(`document.querySelectorAll("canvas").length>0&&[...document.querySelectorAll(".uno-loader")].every(item=>getComputedStyle(item).display==="none")`));
    // 画面は 1 枚の canvas なので、読み上げ用に出る部品の名前と場所を使って操作する。
    await until("読み上げ用の部品",60,()=>read(`(()=>{const start=document.getElementById("uno-enable-accessibility");start?.click();return Boolean(document.getElementById("uno-semantics-root")?.childElementCount);})()`));
    if(process.env.AIGE_DUMP){
        console.log(await read(`[...document.querySelectorAll("#uno-semantics-root *")].map(item=>{const at=item.getBoundingClientRect();return [item.tagName,item.getAttribute("role"),item.getAttribute("aria-label"),item.textContent.slice(0,40),Math.round(at.x),Math.round(at.y),Math.round(at.width),Math.round(at.height)].join("|");}).join("\\n")`));
        await picture("起動");
    }
    // 部品の場所は、入れ子の中でずれることがあるので使わない。
    const press=name=>until(name+" のボタン",20,()=>read(`(()=>{
        const item=[...document.querySelectorAll("#uno-semantics-root button")].find(item=>(item.getAttribute("aria-label")??item.textContent).trim()===${JSON.stringify(name)});
        if(!item||item.disabled||item.getAttribute("aria-disabled")==="true")return false;
        item.click();
        return true;})()`));
    const shown=text=>read(`[...document.querySelectorAll("#uno-semantics-root *")].some(item=>((item.getAttribute("aria-label")??"")+item.textContent+(item.value??"")).includes(${JSON.stringify(text)}))`);
    async function step(name,work){
        const began=Date.now(),before=requested.length;
        const more=await work();
        await picture(name);
        // 「実行」の中身は、すべてブラウザーの中から出る。
        const outside=requested.slice(before).filter(item=>/^\/play\//u.test(item));
        if(outside.length>0)throw Error(name+"で、配信元に頼みました: "+outside.slice(0,5).join(" "));
        if(errors.length>0)throw Error(name+"で誤りが出ました: "+errors.join("\n"));
        result.steps.push({name,seconds:(Date.now()-began)/1000,...more});
        console.log(JSON.stringify(result.steps.at(-1)));
    }
    /** 「実行」を押し、ゲームの最初の絵が出るまで待つ。 */
    async function play(name,check){
        await step(name,async()=>{
            await press("実行");
            const frame=await until("ゲームの絵",900,async()=>{
                if(await shown("実行できませんでした")||await shown("誤りが"))throw Error("実行に失敗しました。");
                if(!await shown("実行中 · 用意"))return null;
                return read(`document.querySelector("iframe[title=ゲーム]").contentWindow.location.pathname`);
            });
            const seen=await check?.();
            const status=await read(`[...document.querySelectorAll("#uno-semantics-root *")].map(item=>item.getAttribute("aria-label")||item.textContent).find(text=>text.startsWith("実行中 · 用意"))`);
            const plan=await read(`(async()=>{let at=await navigator.storage.getDirectory();for(const name of ["aigameengine-studio",${JSON.stringify(project)},".cge","browser-run"])at=await at.getDirectoryHandle(name);return JSON.parse(await (await (await at.getFileHandle("run.json")).getFile()).text());})()`);
            return {frame,status,kind:plan.kind,...seen};
        });
        await press("停止");
        await until("停止",10,()=>read(`!document.querySelector("iframe[title=ゲーム]")`));
    }
    /** ファイル画面が使うのと同じ保存の処理で、1 か所を置き換える。 */
    const change=({path:name,from,to})=>read(`(async()=>{
        const storage=await import("./studio-storage.js"),name=${JSON.stringify(project+"/"+name)};
        const {text,revision}=JSON.parse(await storage.readText(name));
        if(!text.includes(${JSON.stringify(from)}))throw Error("置き換える文字がありません: "+name);
        await storage.saveText(name,text.replace(${JSON.stringify(from)},()=>${JSON.stringify(to)}),revision);})()`);
    const undo=({path:name,from,to})=>change({path:name,from:to,to:from});

    await step("フォルダーを取り込む",async()=>{
        await press("ファイル");
        await send("Page.setInterceptFileChooserDialog",{enabled:true});
        const opened=new Promise(done=>chooser=done);
        await until("作業フォルダー",60,()=>shown("ブラウザーの作業フォルダーを開きました"));
        // メニューの中は、読み上げ用の部品に出ない。ファイルを選ぶ窓も、本物の操作でないと開かない。左上の「…」と、その 2 番目を押す。
        for(const [x,y] of [[269,64],[248,118]]){
            for(const type of ["mouseMoved","mousePressed","mouseReleased"]){
                await send("Input.dispatchMouseEvent",{type,x,y,button:type==="mouseMoved"?"none":"left",buttons:type==="mousePressed"?1:0,clickCount:1});
                await delay(200);
            }
            await delay(700);
        }
        const {backendNodeId}=await Promise.race([opened,delay(10000).then(()=>{throw Error("フォルダーを選ぶ窓が開きません。");})]);
        await send("DOM.setFileInputFiles",{files:[game],backendNodeId});
        await until("取り込み",300,()=>shown("取り込み "));
    });
    const objects=async()=>{await delay(3000);return Object.values(await read(`document.querySelector("iframe[title=ゲーム]").contentWindow.smokeObjects`));};
    let before;
    await play("変更なしで実行",async()=>{
        before=await objects();
        if(before.length===0)throw Error("ゲームが何も描いていません。");
        const missing=lines.find(line=>line.includes("could not be read"));
        if(missing)throw Error("ゲームの素材を読めません。"+missing);
        return {objects:before.length};
    });
    await change(changes.scene);
    await play("シーンを変えて実行",async()=>{
        const after=await objects();
        if(after.length!==before.length)throw Error("描いた物の数が変わりました。");
        // 値はカメラから見た場所。カメラは開いた後も動くので、多くの物に共通する動きを引く。向きは変わらないので、動いた長さで比べる。
        const steps=before.map((at,index)=>at.map((value,axis)=>after[index][axis]-value));
        const common=[0,1,2].map(axis=>steps.map(step=>step[axis]).sort((a,b)=>a-b)[steps.length>>1]);
        const far=steps.map(step=>Math.hypot(...step.map((value,axis)=>value-common[axis])));
        const still=far.filter(length=>length<.05).length,moved=far.filter(length=>Math.abs(length-Math.hypot(...changes.scene.moves))<.05);
        if(moved.length===0||still<before.length/2)throw Error("シーンで動かした物が、ゲームで動いていません。"+JSON.stringify(far));
        return {moved:moved.length};
    });
    await undo(changes.scene);
    await change(changes.code);
    await play("C# を変えて実行",()=>until("C# の変更",30,()=>lines.some(line=>line.includes(changes.code.says))).then(()=>({said:changes.code.says})));
    await undo(changes.code);
    await step("誤りのある C#",async()=>{
        await change({...changes.code,to:changes.code.from+" ここは誤り"});
        await press("実行");
        await until("誤りの知らせ",300,()=>shown("件あるため、実行しません"));
        if(await read(`Boolean(document.querySelector("iframe[title=ゲーム]"))`))throw Error("誤りがあるのに、ゲームを開きました。");
        await undo({...changes.code,to:changes.code.from+" ここは誤り"});
    });
    await step("組み込めない変更",async()=>{
        await read(`import("./studio-storage.js").then(storage=>storage.saveText(${JSON.stringify(project+"/足した.cs")},"class 足した{}",null))`);
        await press("実行");
        await until("作り直しの知らせ",60,()=>shown("束を作り直さないと動かせない変更があります"));
        if(await read(`Boolean(document.querySelector("iframe[title=ゲーム]"))`))throw Error("古い版を開きました。");
        await read(`navigator.storage.getDirectory().then(at=>at.getDirectoryHandle("aigameengine-studio")).then(at=>at.getDirectoryHandle(${JSON.stringify(project)})).then(at=>at.removeEntry("足した.cs"))`);
    });
    await play("元に戻して実行");
    if(changes.whole){
        await change(changes.whole);
        await play("型を足して実行");
    }
    result.passed=true;
}catch(error){
    await failed?.().catch(()=>{});
    result.error=String(error.stack??error);
    process.exitCode=1;
}finally{
    console.log(JSON.stringify(result));
    await writeFile(path.join(evidence,"結果.json"),JSON.stringify(result,null,1));
    socket?.close();
    child.kill();
    server.close();
    await delay(1500);
    await rm(profile,{recursive:true,force:true}).catch(()=>{});
}
