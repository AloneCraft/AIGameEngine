import { spawn } from "node:child_process";
import { createServer } from "node:http";
import { mkdtemp, readFile, stat, writeFile } from "node:fs/promises";
import { createReadStream } from "node:fs";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";

const [rootArg, browserExe, evidenceArg, mode = "game"] = process.argv.slice(2);
if (!rootArg || !browserExe || !evidenceArg) throw Error("Usage: node browser_game_smoke.mjs <published wwwroot> <Chromium executable> <evidence directory> [game|topdown|studio|studio-fallback]");
if (!["game", "topdown", "studio", "studio-fallback"].includes(mode)) throw Error("Expected game, topdown, studio or studio-fallback mode.");
const fallback=mode==="studio-fallback";
const root = path.resolve(rootArg), evidence = path.resolve(evidenceArg);
const profile = await mkdtemp(path.join(evidence, "webgpu-"));
const mime = {".html":"text/html", ".css":"text/css", ".js":"text/javascript", ".mjs":"text/javascript", ".json":"application/json",
    ".wasm":"application/wasm", ".wgsl":"text/plain", ".png":"image/png", ".svg":"image/svg+xml", ".woff2":"font/woff2"};
const server = createServer(async (req, res) => {
    try {
        const rel = decodeURIComponent(new URL(req.url, "http://localhost").pathname).replace(/^\/+/, "") || "index.html";
        const file = path.resolve(root, rel);
        if (!file.startsWith(root + path.sep) || !(await stat(file)).isFile()) throw Error();
        res.setHeader("Content-Type", mime[path.extname(file)] ?? "application/octet-stream");
        createReadStream(file).on("error", () => res.destroy()).pipe(res);
    } catch { res.writeHead(404).end(); }
});
await new Promise(r => server.listen(0, "127.0.0.1", r));
const origin="http://127.0.0.1:"+server.address().port;
// Linux の画面の無い環境では、画面の合成にも SwiftShader の Vulkan を使わないと、WebGPU の機器がすぐ失われる。root で動かすときはサンドボックスを使えない。
const linuxArguments = process.platform !== "linux" ? [] : ["--enable-features=Vulkan","--use-vulkan=swiftshader","--use-angle=swiftshader",
    ...(process.getuid() === 0 ? ["--no-sandbox"] : [])];
const child = spawn(browserExe, [...linuxArguments,"--headless=new","--no-first-run","--disable-extensions","--disable-background-networking",
    "--disable-sync","--remote-debugging-port=0","--enable-unsafe-webgpu","--enable-unsafe-swiftshader",
    "--use-webgpu-adapter=swiftshader","--use-gpu-in-tests","--user-data-dir="+profile,"about:blank"], {stdio:"ignore",windowsHide:true});
let ws;
try {
    let port;
    for (let i=0;i<100 && !port;i++) {
        try {port=(await readFile(path.join(profile,"DevToolsActivePort"),"utf8")).split(/\r?\n/)[0];} catch {await delay(200);}
    }
    const pages=await (await fetch("http://127.0.0.1:"+port+"/json/list")).json();
    ws=new WebSocket(pages.find(p=>p.type==="page").webSocketDebuggerUrl);
    await new Promise((ok,fail)=>{ws.onopen=ok;ws.onerror=fail;});
    let id=0;const replies=new Map(), errors=[], consoleErrors=[];
    let japaneseFontRequest, japaneseFontLoaded=false;
    ws.onclose=()=>{for(const pending of replies.values())pending.fail(Error("接続が閉じられました。"));replies.clear();};
    function send(method,params={}) {
        const serial=++id;
        return new Promise((ok,fail)=>{replies.set(serial,{ok,fail});ws.send(JSON.stringify({id:serial,method,params}));});
    }
    ws.onmessage=({data})=>{
        const msg=JSON.parse(data);
        if(msg.id){const p=replies.get(msg.id);replies.delete(msg.id);if(msg.error)p.fail(Error(msg.error.message));else p.ok(msg.result);}
        if(msg.method==="Runtime.exceptionThrown")errors.push(msg.params.exceptionDetails.exception?.description??msg.params.exceptionDetails.text);
        if(msg.method==="Runtime.consoleAPICalled" && msg.params.type==="error") {
            for(const arg of msg.params.args)consoleErrors.push(arg.description??arg.value);
        }
        if(fallback&&msg.method==="Network.responseReceived"){
            const url=new URL(msg.params.response.url);
            if(url.origin===origin&&url.pathname.endsWith("/Assets/Fonts/NotoSansJP.ttf")&&msg.params.response.status===200){
                japaneseFontRequest=msg.params.requestId;
            }
        }
        if(fallback&&msg.method==="Network.loadingFinished"&&msg.params.requestId===japaneseFontRequest){
            japaneseFontLoaded=true;
        }
    };
    await send("Page.enable");await send("Runtime.enable");
    if(fallback){
        await send("Network.enable");
        await send("Network.setBlockedURLs",{urls:["https://*"]});
    }
    await send("Page.addScriptToEvaluateOnNewDocument",{source:`
        window.gameProbe={meshDraws:0,frames:0};
        for(const type of ["pointerdown","keydown","keyup"]){
            document.addEventListener(type,event=>(gameProbe.input??=[]).push([event.type,event.code,event.target.tagName]),true);
        }
        ${fallback ? 'Object.defineProperty(navigator,"gpu",{value:undefined});' : ''}
        const logError=console.error.bind(console);
        console.error=(...values)=>logError(...values.map(value=>value?.stack??value));
        if(typeof GPURenderPassEncoder!=="undefined"){
            const draw=GPURenderPassEncoder.prototype.draw, submit=GPUQueue.prototype.submit;
            const write=GPUQueue.prototype.writeBuffer;
            GPUQueue.prototype.writeBuffer=function(buffer,offset,data,start=0,...rest){
                if(buffer.label==="aige-camera"){
                    const view=ArrayBuffer.isView(data);
                    const bytes=new DataView(view?data.buffer:data,view?data.byteOffset+start*data.BYTES_PER_ELEMENT:start,32);
                    gameProbe.camera=[16,20,24,0].map(i=>bytes.getFloat32(i,true));
                }
                if(buffer.label==="aige-object-0"){
                    gameProbe.firstObject=Array.from(data.subarray(12,15));
                }
                if(buffer.label.startsWith("aige-object-")&&data.length>=52&&data[40]>0){
                    gameProbe.worldGridCell=data[40];
                }
                return write.call(this,buffer,offset,data,start,...rest);
            };
            let draws=0;
            GPURenderPassEncoder.prototype.draw=function(...a){
                if(${mode === "studio" ? "a[0]===36" : "a[0]>3"}){gameProbe.meshDraws++;draws++;}
                return draw.apply(this,a);
            };
            GPUQueue.prototype.submit=function(...a){
                gameProbe.frames++;
                gameProbe.lastDraws=draws;
                gameProbe.maxDraws=Math.max(gameProbe.maxDraws??0,draws);
                draws=0;
                return submit.apply(this,a);
            };
        }`});
    await send("Page.navigate",{url:origin+"/"});
    const passed=state=>fallback
        ? state?.uiReady && state.meshDraws===0 && state.frames===0
        : state?.meshDraws>=(mode==="studio"?3:1) && state.frames>=3 && (mode!=="studio" || state.uiReady);
    let state;
    for(let i=0;i<180;i++){
        await delay(1000);
        const result=await send("Runtime.evaluate",{expression:`({...window.gameProbe,
            uiReady:[...document.styleSheets].some(s=>s.href?.includes("uno-bootstrap.css") && s.cssRules.length>0)
                && [...document.querySelectorAll("canvas")].some(c=>c.clientWidth>300 && c.clientHeight>200)
                && [...document.querySelectorAll(".uno-loader")].every(l=>getComputedStyle(l).display==="none"),
            status:document.querySelector("output")?.textContent})`,returnByValue:true});
        state=result.result.value;
        if(errors.length || (state?.status && !state.status.startsWith("ゲームを読み込んで")))throw Error(JSON.stringify({state,errors,consoleErrors}));
        if(passed(state))break;
    }
    if(!passed(state))throw Error("The rendered output did not pass: "+JSON.stringify({mode,state,errors,consoleErrors}));
    if(fallback){
        for(let sample=0;sample<80&&!japaneseFontLoaded;sample++)await delay(100);
        if(!japaneseFontLoaded)throw Error("Skia did not load the bundled Japanese font with external HTTPS disabled.");
        state.localJapaneseFontLoaded=true;
        await delay(1500);
    }
    if(mode==="topdown"){
        const read=async expression=>(await send("Runtime.evaluate",{expression,returnByValue:true})).result.value;
        await delay(750);
        const before=await read("({...gameProbe})");
        if(!(before.worldGridCell>0))throw Error("TopDown did not submit the imported world grid to WebGPU.");
        const [width,height]=await read("[innerWidth,innerHeight]");
        const at={x:Math.round(width*.62),y:Math.round(height*.54),button:"left",clickCount:1};
        await send("Input.dispatchMouseEvent",{type:"mousePressed",buttons:1,...at});
        await delay(40);
        await send("Input.dispatchMouseEvent",{type:"mouseReleased",buttons:0,...at});
        let after;
        let distance=0;
        for(let sample=0;sample<25;sample++){
            await delay(160);
            after=await read("({...gameProbe})");
            distance=Math.hypot(...after.firstObject.map((value,i)=>value-before.firstObject[i]));
            if(distance>.05&&after.maxDraws>before.maxDraws)break;
        }
        if(distance<=.05||after.maxDraws<=before.maxDraws||errors.length||consoleErrors.length){
            throw Error("TopDown click did not render a destination marker and move the camera: "+JSON.stringify({before,after,distance,errors,consoleErrors}));
        }
        state.clickMove={distance,initialDraws:before.maxDraws,destinationDraws:after.maxDraws};
    }
    if(mode==="studio"){
        const before=state.meshDraws;
        await send("Emulation.setDeviceMetricsOverride",{width:1040,height:680,deviceScaleFactor:1.5,mobile:false});
        await delay(1500);
        const resized=(await send("Runtime.evaluate",{expression:"gameProbe.meshDraws",returnByValue:true})).result.value;
        if(resized<=before||errors.length)throw Error("Studio viewport stopped during resize: "+JSON.stringify(errors));
        state.resizedMeshDraws=resized;
        const click=type=>send("Input.dispatchMouseEvent",{type,x:520,y:300,button:"left",clickCount:1});
        await click("mousePressed");await click("mouseReleased");
        const position=async()=>(await send("Runtime.evaluate",{expression:"gameProbe.camera",returnByValue:true})).result.value;
        async function checkMove(letter,axis,direction){
            const start=await position();
            const key=type=>send("Input.dispatchKeyEvent",{type,key:letter.toLowerCase(),code:"Key"+letter,
                text:type==="keyDown"?letter.toLowerCase():"",
                windowsVirtualKeyCode:letter.charCodeAt(0),nativeVirtualKeyCode:letter.charCodeAt(0)});
            await key("keyDown");
            let moving;
            for(let sample=0;sample<12;sample++){
                await delay(150);
                moving=await position();
                if(start&&moving&&(moving[axis]-start[axis])*direction>.08)break;
            }
            await key("keyUp");
            await delay(250);
            const released=await position();
            await delay(250);
            const stopped=await position();
            if(!start||!moving||(moving[axis]-start[axis])*direction<=.08||stopped?.[axis]!==released?.[axis]||errors.length){
                const input=(await send("Runtime.evaluate",{expression:"gameProbe.input",returnByValue:true})).result.value;
                throw Error(letter+" did not move and stop the camera: "+JSON.stringify({start,moving,released,stopped,input,errors}));
            }
            return stopped[axis]-start[axis];
        }
        state.wasd={W:await checkMove("W",2,1),A:await checkMove("A",0,-1),S:await checkMove("S",2,-1),D:await checkMove("D",0,1)};
        const beforeLook=await position();
        await send("Input.dispatchMouseEvent",{type:"mousePressed",x:520,y:300,button:"right",buttons:2,clickCount:1});
        await send("Input.dispatchMouseEvent",{type:"mouseMoved",x:552,y:300,button:"right",buttons:2});
        await send("Input.dispatchMouseEvent",{type:"mouseReleased",x:552,y:300,button:"right",clickCount:1});
        await delay(350);
        const afterLook=await position();
        if(Math.abs(afterLook[3]-beforeLook[3])<.05||errors.length){
            throw Error("Right drag did not turn the camera: "+JSON.stringify({beforeLook,afterLook,errors}));
        }
        state.rightDragYaw=afterLook[3]-beforeLook[3];
    }
    const image=await send("Page.captureScreenshot",{format:"png"});
    await writeFile(path.join(profile,"frame.png"),Buffer.from(image.data,"base64"));
    console.log(JSON.stringify({state,profile}));
    await send("Browser.close").catch(()=>{});
} finally {
    ws?.close();child.kill();server.close();
}
