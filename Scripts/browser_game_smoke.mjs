import { spawn } from "node:child_process";
import { createServer } from "node:http";
import { mkdtemp, readFile, stat, writeFile } from "node:fs/promises";
import { createReadStream } from "node:fs";
import path from "node:path";
import { createHash } from "node:crypto";
import { setTimeout as delay } from "node:timers/promises";
import {prepareBrowserScene,verifyBrowserScene} from "./browser_studio_scene.mjs";

const [rootArg, browserExe, evidenceArg, mode = "game", ...options] = process.argv.slice(2);
if (!rootArg || !browserExe || !evidenceArg) throw Error("Usage: node browser_game_smoke.mjs <published wwwroot> <Chromium executable> <evidence directory> [game|topdown|studio|studio-fallback] [--hardware] [--cross-frame-fixture] [--virtual-shadow-order] [--pickup [--standard-gamepad] [--touch-move]] [--fbx-playback] [--frame-profile] [--keyboard-move [--switch-tab] [--checkpoint-course [--mesh-shape=triangles:sha256]]|--gamepad-drive]");
if (!["game", "topdown", "studio", "studio-fallback"].includes(mode)) throw Error("Expected game, topdown, studio or studio-fallback mode.");
const fallback=mode==="studio-fallback";
const editScene=options.includes("--edit-scene");
if(editScene&&mode!=="studio")throw Error("--edit-scene requires studio mode.");
const hardware=options.includes("--hardware");
const crossFrame=options.includes("--cross-frame-fixture");
const virtualShadowOrder=options.includes("--virtual-shadow-order");
const pickup=options.includes("--pickup");
const standardGamepad=options.includes("--standard-gamepad");
const touchMove=options.includes("--touch-move");
const fbxPlayback=options.includes("--fbx-playback");
const frameProfile=options.includes("--frame-profile");
const keyboardMove=options.includes("--keyboard-move");
const switchTab=options.includes("--switch-tab");
const checkpointCourse=options.includes("--checkpoint-course");
// 固定カメラの照合用に、合格した時点の画面を final.png として残す。
const captureFinal=options.includes("--capture");
const shapeOption=options.find(option=>option.startsWith("--mesh-shape="))?.slice("--mesh-shape=".length);
const shape=shapeOption?.match(/^([1-9]\d*):([a-f0-9]{64})$/);
if(shapeOption!==undefined&&(!shape||!checkpointCourse||!Number.isSafeInteger(Number(shape[1])))){
    throw Error("--mesh-shape requires --checkpoint-course and triangle-count:sha256.");
}
const checkpointWav=options.find(option=>option.startsWith("--checkpoint-wav="))?.slice("--checkpoint-wav=".length);
const checkpointWavStartsOption=options.find(option=>option.startsWith("--checkpoint-wav-starts="));
const checkpointWavStarts=checkpointWavStartsOption===undefined?2:Number(checkpointWavStartsOption.slice("--checkpoint-wav-starts=".length));
if(checkpointWavStartsOption!==undefined&&(!checkpointWav||!Number.isSafeInteger(checkpointWavStarts)||checkpointWavStarts<1)){
    throw Error("--checkpoint-wav-starts requires --checkpoint-wav and a positive integer.");
}
const gamepadDrive=options.includes("--gamepad-drive");
const movement=keyboardMove||gamepadDrive;
const emulatedGamepad=standardGamepad||gamepadDrive;
if(options.some(option=>!option.startsWith("--checkpoint-wav=")&&!option.startsWith("--checkpoint-wav-starts=")&&!option.startsWith("--mesh-shape=")&&!["--hardware","--cross-frame-fixture","--virtual-shadow-order","--pickup","--standard-gamepad","--touch-move","--fbx-playback","--frame-profile","--keyboard-move","--gamepad-drive","--switch-tab","--checkpoint-course","--edit-scene","--capture"].includes(option)))throw Error("Unknown browser smoke option.");
if(checkpointWav&&!checkpointCourse)throw Error("--checkpoint-wav requires --checkpoint-course.");
if(switchTab&&!keyboardMove)throw Error("--switch-tab requires --keyboard-move.");
if(checkpointCourse&&!keyboardMove)throw Error("--checkpoint-course requires --keyboard-move.");
if(movement&&(mode!=="game"||fbxPlayback||keyboardMove&&gamepadDrive))throw Error("Select one movement input in game mode without --fbx-playback.");
if(frameProfile&&(mode!=="topdown"||pickup))throw Error("--frame-profile requires the TopDown movement test.");
if(fbxPlayback&&mode!=="game")throw Error("--fbx-playback requires game mode with no movement input.");
if(fallback&&hardware)throw Error("--hardware requires game, topdown or studio mode.");
if(pickup&&mode!=="topdown")throw Error("--pickup requires topdown mode.");
if(standardGamepad&&!pickup)throw Error("--standard-gamepad requires --pickup.");
if(touchMove&&!pickup)throw Error("--touch-move requires --pickup.");
if(crossFrame&&mode!=="topdown")throw Error("--cross-frame-fixture requires topdown mode.");
if(virtualShadowOrder&&mode!=="topdown")throw Error("--virtual-shadow-order requires topdown mode.");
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
        if((mode==="topdown"||movement)&&rel==="game.js"){
            const source=await readFile(file,"utf8");
            const packet="const frame=new Float32Array(bytes.buffer,bytes.byteOffset,bytes.byteLength/4);";
            const advance="const bytes=api.Frame(Math.round(elapsed*1000));";
            if(!source.includes(packet)||!source.includes(advance))throw Error("The browser game frame entry point changed");
            const play="source.start();";
            if((pickup||checkpointWav)&&!source.includes(play))throw Error("The browser audio entry point changed");
            let instrumented=pickup?source.replace(play,`${play} gameProbe.sounds.push({id,volume,pan});`):source;
            if(checkpointWav)instrumented=source.replace(play,`${play}
                gameProbe.sounds.push({id,volume,pan});
                if(pcm)crypto.subtle.digest("SHA-256",new Uint8Array(pcm).slice()).then(bytes=>{
                    (gameProbe.soundDigests??={})[id]=Array.from(new Uint8Array(bytes),x=>x.toString(16).padStart(2,"0")).join("");
                });`);
            if(shape){
                const readMesh="const data=api.Mesh(id);";
                const geometryPass=instrumented.indexOf("pass.setPipeline(geometry);");
                const draw=instrumented.indexOf("pass.draw(mesh.count);",geometryPass);
                if(!instrumented.includes(readMesh)||geometryPass<0||draw<0)throw Error("Static mesh draw entry changed");
                instrumented=instrumented.slice(0,draw)+`
                    if(gameProbe.meshGeometry?.[frame[i]]){
                        (gameProbe.meshInstances??={})[instance]={id:frame[i],cameraRelative:Array.from(frame.subarray(i+13,i+16))};
                    }
                `+instrumented.slice(draw);
                instrumented=instrumented.replace(readMesh,readMesh+`
                    if(data.byteLength===${Number(shape[1])}*3*24){
                        const floats=new Float32Array(data.buffer,data.byteOffset,data.byteLength/4), points=[];
                        for(let vertex=0;vertex<floats.length;vertex+=6)points.push(Array.from(floats.subarray(vertex,vertex+3)));
                        (gameProbe.meshGeometry??={})[id]=points;
                    }
                `);
            }
            if(emulatedGamepad)instrumented=instrumented.replace("pollGamepad();",`pollGamepad();
                gameProbe.padStatus={focus:document.hasFocus(),exported:typeof api.Gamepad,buttons:padSnapshot?.[0]??null,rightTrigger:padSnapshot?.[6]??null};`);
            if(frameProfile){
                for(const [call,key] of [["renderVirtualShadows(encoder,frame,hasShadow);","virtualShadowMilliseconds"],
                    ["renderLocalLights(encoder,frame);","localShadowMilliseconds"]]){
                    if(!instrumented.includes(call))throw Error("Browser frame profiling entry changed: "+key);
                    instrumented=instrumented.replace(call,`{
                        const started=performance.now();
                        ${call}
                        gameProbe.timing.frames.at(-1).${key}=performance.now()-started;
                    }`);
                }
                const finish='status.textContent="";requestAnimationFrame(draw);';
                if(!instrumented.includes(finish))throw Error("Browser frame profiling finish entry changed.");
                instrumented=instrumented.replace(finish,
                    "gameProbe.timing.frames.at(-1).drawCpuMilliseconds=performance.now()-advanceStart;"+finish);
            }
            if(mode==="topdown")instrumented=instrumented.replace(advance,`
                const advanceStart=performance.now();
                ${advance}
                gameProbe.timing.frames.push({phase:gameProbe.timing.phase,elapsed,
                    advanceMilliseconds:performance.now()-advanceStart});
            `);
            res.end(instrumented.replace(packet,packet+`
                ${shape?"gameProbe.meshInstances={};":""}
                window.gameProbe.draws=[];
                for(let i=headerSize;i+drawStride<=frame.length;i+=drawStride){
                    window.gameProbe.draws.push({mesh:frame[i],position:[frame[i+13],frame[i+14],frame[i+15]]
                        ${movement?",drawFlags:frame[i+48]":""}});
                }
            `));
            return;
        }
        let asset=file;
        // Uno emits a gzip companion for each fingerprinted WebAssembly resource.
        // Serve it with the original MIME type so Chromium verifies the decoded bytes.
        if(path.extname(file)===".wasm"&&/(?:^|,\s*)gzip(?:,|\s*$)/i.test(req.headers["accept-encoding"]??"")){
            res.setHeader("Vary","Accept-Encoding");
            const gzip=await stat(file+".gz").catch(error=>{
                if(error.code!=="ENOENT"){throw error;}
                return null;
            });
            if(gzip?.isFile()){
                asset=file+".gz";
                res.setHeader("Content-Encoding","gzip");
                res.setHeader("Content-Length",gzip.size);
            }
        }
        createReadStream(asset).on("error", () => res.destroy()).pipe(res);
    } catch { res.writeHead(404).end(); }
});
await new Promise(r => server.listen(0, "127.0.0.1", r));
const origin="http://127.0.0.1:"+server.address().port;
const adapterFlags=hardware?[]:["--enable-unsafe-swiftshader","--use-webgpu-adapter=swiftshader","--use-gpu-in-tests"];
const child = spawn(browserExe, ["--headless=new","--no-first-run","--disable-extensions","--disable-background-networking",
    "--disable-sync","--remote-debugging-port=0","--enable-unsafe-webgpu",...adapterFlags,
    "--user-data-dir="+profile,"about:blank"], {stdio:"ignore",windowsHide:true});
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
    const crossFrameVelocities=new Map();
    const fbxJointTranslations=new Set();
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
        if(crossFrame&&msg.method==="Runtime.consoleAPICalled"){
            for(const arg of msg.params.args){
                const result=arg.value?.match?.(/CGE-CROSS-FRAME-VERIFY ([\da-f-]{36}) (-?\d+) (\d+)\b/);
                if(result){crossFrameVelocities.set(result[1],{velocity:Number(result[2]),tick:Number(result[3])});}
            }
        }
        if(fbxPlayback&&msg.method==="Runtime.consoleAPICalled"){
            for(const arg of msg.params.args){
                const pose=arg.value?.match?.(/^FBX-PLAYBACK .*j0_translation=(-?\d+\.\d+,-?\d+\.\d+,-?\d+\.\d+)$/);
                if(pose)fbxJointTranslations.add(pose[1]);
            }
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
    if(pickup||fbxPlayback||movement)await send("Emulation.setDeviceMetricsOverride",{width:1280,height:720,deviceScaleFactor:1,mobile:false});
    if(emulatedGamepad)await send("Emulation.setFocusEmulationEnabled",{enabled:true});
    if(fallback){
        await send("Network.enable");
        await send("Network.setBlockedURLs",{urls:["https://*"]});
    }
    await send("Page.addScriptToEvaluateOnNewDocument",{source:`
        window.gameProbe={meshDraws:0,frames:0,sounds:[]};
        if(${fbxPlayback}&&typeof GPUCommandEncoder!=="undefined"){
            gameProbe.skinningPasses=0;
            const begin=GPUCommandEncoder.prototype.beginComputePass;
            GPUCommandEncoder.prototype.beginComputePass=function(descriptor){
                if(descriptor?.label==="aige-skinning"){gameProbe.skinningPasses++;}
                return begin.call(this,descriptor);
            };
        }
        if(${emulatedGamepad})Object.defineProperty(navigator,"getGamepads",{value:()=>[gameProbe.pad??null]});
        if(${mode==="topdown"})gameProbe.timing={phase:"startup",frames:[],warnings:[]};
        if(${hardware}&&navigator.gpu){
            const requestAdapter=GPU.prototype.requestAdapter;
            GPU.prototype.requestAdapter=async function(...args){
                const adapter=await requestAdapter.apply(this,args);
                if(adapter){
                    const info=adapter.info;
                    gameProbe.adapter={vendor:info.vendor,architecture:info.architecture,
                        fallback:info.isFallbackAdapter??adapter.isFallbackAdapter};
                }
                return adapter;
            };
        }
        for(const type of ["pointerdown","keydown","keyup"]){
            document.addEventListener(type,event=>(gameProbe.input??=[]).push([event.type,event.code,event.target.tagName,event.pointerType]),true);
        }
        ${fallback ? 'Object.defineProperty(navigator,"gpu",{value:undefined});' : ''}
        const logError=console.error.bind(console);
        console.error=(...values)=>{
            const text=values.map(value=>value?.stack??value);
            if(gameProbe.timing&&typeof text[0]==="string"&&text[0].startsWith("CGE-FIXED-TICK-OVERRUN ")){
                gameProbe.timing.warnings.push({phase:gameProbe.timing.phase,frame:gameProbe.timing.frames.length,message:text[0]});
            }
            logError(...text);
        };
        if(typeof GPURenderPassEncoder!=="undefined"){
            const draw=GPURenderPassEncoder.prototype.draw, submit=GPUQueue.prototype.submit;
            const write=GPUQueue.prototype.writeBuffer;
            const captureVirtualShadowOrder=${virtualShadowOrder};
            let shadowTable,shadowFrame;
            if(captureVirtualShadowOrder){
                gameProbe.shadowFrames=[];
                const begin=GPUCommandEncoder.prototype.beginRenderPass;
                const viewport=GPURenderPassEncoder.prototype.setViewport;
                const end=GPURenderPassEncoder.prototype.end;
                const pages=new WeakMap();
                GPUCommandEncoder.prototype.beginRenderPass=function(descriptor){
                    const pass=begin.call(this,descriptor);
                    if(descriptor.label==="aige-virtual-shadow-pages"&&shadowTable){
                        pages.set(pass,{table:shadowTable,sequence:[]});
                    }
                    return pass;
                };
                GPURenderPassEncoder.prototype.setViewport=function(x,y,...rest){
                    const entry=pages.get(this);
                    if(entry){
                        const {tileSize,columns,detail}=entry.table;
                        const slot=y/tileSize*columns+x/tileSize+1;
                        entry.sequence.push(detail.has(slot)?"detail":"outer");
                    }
                    return viewport.call(this,x,y,...rest);
                };
                GPURenderPassEncoder.prototype.end=function(){
                    end.call(this);
                    const entry=pages.get(this);
                    if(entry)shadowFrame={phase:gameProbe.timing.phase,sequence:entry.sequence};
                };
            }
            GPUQueue.prototype.writeBuffer=function(buffer,offset,data,start=0,...rest){
                if(captureVirtualShadowOrder&&buffer.label==="aige-virtual-shadow-table"){
                    // ShadowPages は設定を f32、ページ番号を同じバイト列の i32 で転送する。
                    const base=data.byteOffset+start*data.BYTES_PER_ELEMENT;
                    const header=new Float32Array(data.buffer,base,24);
                    const detailCount=header[23]**2;
                    const detail=detailCount?new Int32Array(data.buffer,base+(24+header[17]**2+16)*4,detailCount):[];
                    shadowTable={tileSize:header[19],columns:header[18],detail:new Set(detail)};
                }
                if(buffer.label==="aige-camera"){
                    const view=ArrayBuffer.isView(data);
                    const bytes=new DataView(view?data.buffer:data,view?data.byteOffset+start*data.BYTES_PER_ELEMENT:start,32);
                    gameProbe.camera=[16,20,24,0].map(i=>bytes.getFloat32(i,true));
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
                const result=submit.apply(this,a);
                if(shadowFrame){
                    gameProbe.shadowFrames.push(shadowFrame);
                    shadowFrame=undefined;
                }
                gameProbe.frames++;
                gameProbe.lastDraws=draws;
                gameProbe.maxDraws=Math.max(gameProbe.maxDraws??0,draws);
                draws=0;
                return result;
            };
        }`});
    if(editScene)await prepareBrowserScene(send);
    await send("Page.navigate",{url:origin+(frameProfile?"/?profile=ecs":"/")});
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
    if(captureFinal){
        const final=await send("Page.captureScreenshot",{format:"png"});
        await writeFile(path.join(profile,"final.png"),Buffer.from(final.data,"base64"));
    }
    if(hardware&&(!state.adapter?.vendor||state.adapter.fallback!==false)){
        throw Error("A hardware WebGPU adapter was not verified: "+JSON.stringify(state.adapter));
    }
    if(movement){
        const read=async expression=>(await send("Runtime.evaluate",{expression,returnByValue:true})).result.value;
        function matchingMeshPlacements(points,instances){
            // Compare the positions actually sent to WebGPU to the cooked mesh's unordered triangles.
            const compare=(a,b)=>{for(let i=0;i<a.length;i++){if(a[i]!==b[i])return a[i]-b[i];}return 0;};
            const matches=[];
            for(const [id,vertices] of Object.entries(points)){
                const triangles=[];
                for(let i=0;i<vertices.length;i+=3)triangles.push(vertices.slice(i,i+3).sort(compare).flat());
                const coordinates=triangles.sort(compare).flat(), bytes=Buffer.alloc(coordinates.length*4);
                coordinates.forEach((value,i)=>bytes.writeFloatLE(value===0?0:value,i*4));
                if(createHash("sha256").update(bytes).digest("hex")===shape[2])matches.push(Number(id));
            }
            return Object.values(instances).filter(instance=>matches.includes(instance.id));
        }
        if(shape){
            const placements=matchingMeshPlacements(state.meshGeometry??{},state.meshInstances??{});
            if(!placements.length)throw Error("The expected static mesh was not drawn in the WebGPU geometry pass");
            state.verifiedMesh={triangleCount:Number(shape[1]),sha256:shape[2],placements};
            delete state.meshGeometry;
            delete state.meshInstances;
            const image=await send("Page.captureScreenshot",{format:"png"});
            await writeFile(path.join(profile,"course-start.png"),Buffer.from(image.data,"base64"));
        }
        if(checkpointCourse){
            const initial=await read(`(() => {
                const hud=document.querySelector("#screen-text");
                gameProbe.hudHistory=[hud.textContent];
                new MutationObserver(()=>{
                    if(gameProbe.hudHistory.at(-1)!==hud.textContent)gameProbe.hudHistory.push(hud.textContent);
                }).observe(hud,{subtree:true,childList:true,characterData:true});
                return hud.textContent;
            })()`);
            if(!initial?.includes("Checkpoints 0/2"))throw Error("コースの開始 HUD を確認できません。 "+initial);
        }
        const drawPositions=async()=>{
            const groups=Map.groupBy(await read("gameProbe.draws"),draw=>draw.mesh);
            return new Map([...groups].filter(([,items])=>items.length===1).map(([id,[draw]])=>[id,draw.position]));
        };
        // Static meshes move by the same vector in the camera-relative draw packet.
        const shifts=(before,after)=>[...before].flatMap(([mesh,[x,,z]])=>{
            if(!after.has(mesh))return [];
            const [nextX,,nextZ]=after.get(mesh);
            return [{mesh,x:nextX-x,z:nextZ-z}];
        });
        const length=({x,z})=>Math.hypot(x,z);
        const matchingMove=positions=>positions.find(candidate=>length(candidate)>.15&&positions.some(other=>
            other.mesh!==candidate.mesh&&Math.hypot(candidate.x-other.x,candidate.z-other.z)<.025));
        const trigger=value=>read(`gameProbe.pad={index:0,connected:true,mapping:"standard",axes:[0,0,0,0],
            buttons:Array.from({length:17},(_,index)=>({pressed:index===7&&${value}>0,value:index===7?${value}:0}))}; true`);
        if(gamepadDrive)await trigger(0);
        await delay(500);
        const idleStart=await drawPositions();
        await delay(500);
        const start=await drawPositions();
        const idle=matchingMove(shifts(idleStart,start));
        const key={key:"w",code:"KeyW",windowsVirtualKeyCode:87,nativeVirtualKeyCode:87};
        if(gamepadDrive)await trigger(0.75);
        else await send("Input.dispatchKeyEvent",{type:"rawKeyDown",...key});
        let shift, activeTrigger;
        try{
            for(let sample=0;sample<24&&!shift;sample++){
                await delay(125);
                shift=matchingMove(shifts(start,await drawPositions()));
            }
            if(gamepadDrive)activeTrigger=await read("gameProbe.padStatus?.rightTrigger");
            if(switchTab){
                await read('gameProbe.visibility=[]; document.addEventListener("visibilitychange",()=>gameProbe.visibility.push(document.visibilityState)); true');
                const current=pages.find(page=>page.type==="page").id;
                const {targetId}=await send("Target.createTarget",{url:"about:blank"});
                try{
                    await send("Target.activateTarget",{targetId});
                    for(let i=0;i<40&&!(await read("document.hidden"));i++)await delay(50);
                    if(!(await read("document.hidden")))throw Error("ゲームのタブを非表示にできませんでした。");
                    await send("Target.activateTarget",{targetId:current});
                    for(let i=0;i<40&&(await read("document.hidden"));i++)await delay(50);
                    const visibility=await read("gameProbe.visibility");
                    if(!visibility.includes("hidden")||visibility.at(-1)!=="visible")throw Error("タブ復帰が観測できません。");
                    await delay(500);
                    const resumed=await drawPositions();
                    const frame=await read("gameProbe.frames");
                    await delay(500);
                    const drift=matchingMove(shifts(resumed,await drawPositions()));
                    const framesAfterResume=await read("gameProbe.frames")-frame;
                    if(drift||framesAfterResume<=0)throw Error("復帰後の入力解除または描画継続を確認できません。 "+JSON.stringify({visibility,drift,framesAfterResume}));
                    state.tabSwitch={visibility,framesAfterResume};
                }finally{await send("Target.closeTarget",{targetId});}
            }
        }finally{
            if(gamepadDrive)await trigger(0);
            else await send("Input.dispatchKeyEvent",{type:"keyUp",...key});
        }
        await delay(500);
        if(gamepadDrive){
            const released=await read("gameProbe.padStatus");
            if(idle||!shift||activeTrigger!==0.75||released?.rightTrigger!==0||errors.length){
                throw Error("The right trigger did not drive the game: "+JSON.stringify({idle,shift,activeTrigger,released,errors,profile}));
            }
            state.gamepadDrive={...shift,horizontalDistance:length(shift),activeTrigger,releasedTrigger:released.rightTrigger};
        }else{
            const release=await drawPositions();
            await delay(500);
            const drift=matchingMove(shifts(release,await drawPositions()));
            const input=await read("gameProbe.input");
            if(idle||!shift||drift||errors.length||!input?.some(([type,code])=>type==="keydown"&&code==="KeyW")){
                throw Error("W did not move and stop the game camera: "+JSON.stringify({idle,shift,drift,input,errors,profile}));
            }
            state.keyboardMovement={...shift,horizontalDistance:length(shift)};
        }
        if(checkpointCourse){
            const hud=()=>read('document.querySelector("#screen-text")?.textContent??""');
            async function waitForCourse(text){
                const timeout=Date.now()+30000;
                while(Date.now()<timeout){
                    if((await hud()).includes(text))return;
                    await delay(50);
                }
                throw Error("コースの表示が切り替わりません。 "+text+" / "+await hud());
            }
            async function tap(letter){
                const shortcut={key:letter,code:"Key"+letter.toUpperCase(),windowsVirtualKeyCode:letter.toUpperCase().charCodeAt(0)};
                await send("Input.dispatchKeyEvent",{type:"rawKeyDown",...shortcut});
                try{await delay(130);}finally{await send("Input.dispatchKeyEvent",{type:"keyUp",...shortcut});}
            }
            await send("Input.dispatchKeyEvent",{type:"rawKeyDown",...key});
            try{await waitForCourse("Checkpoints 1/2");}
            finally{await send("Input.dispatchKeyEvent",{type:"keyUp",...key});}
            await tap("k");
            await tap("n");
            await waitForCourse("Checkpoints 0/2");
            await tap("l");
            await waitForCourse("Checkpoints 1/2");
            await send("Input.dispatchKeyEvent",{type:"rawKeyDown",...key});
            try{
                await waitForCourse("Exit reached");
            }finally{await send("Input.dispatchKeyEvent",{type:"keyUp",...key});}
            const history=await read("gameProbe.hudHistory");
            let from=0;
            for(const expected of ["Checkpoints 0/2","Checkpoints 1/2","Checkpoints 2/2","Exit reached"]){
                const index=history.findIndex((text,index)=>index>=from&&text.includes(expected));
                if(index<0)throw Error("通過順を確認できません。 "+JSON.stringify(history));
                from=index;
            }
            let checkpointAudio;
            if(checkpointWav){
                const wave=await readFile(checkpointWav);
                if(wave.toString("ascii",0,4)!=="RIFF"||wave.toString("ascii",8,12)!=="WAVE")throw Error("Expected a WAV file.");
                let pcm;
                for(let offset=12;offset+8<=wave.length;){
                    const size=wave.readUInt32LE(offset+4);
                    if(offset+8+size>wave.length)throw Error("Truncated WAV chunk.");
                    if(wave.toString("ascii",offset,offset+4)==="data"){pcm=wave.subarray(offset+8,offset+8+size);break;}
                    offset+=8+size+(size%2);
                }
                if(!pcm?.length)throw Error("Missing WAV PCM data.");
                const digest=createHash("sha256").update(pcm).digest("hex");
                const starts=await read(`gameProbe.sounds.filter(sound=>gameProbe.soundDigests?.[sound.id]===${JSON.stringify(digest)}).length`);
                if(starts!==checkpointWavStarts)throw Error("チェックポイント音の出力を確認できません。 "+JSON.stringify({starts,digest,expected:checkpointWavStarts}));
                checkpointAudio={starts,pcmSha256:digest};
            }
            await send("Page.reload");
            await waitForCourse("Exit reached");
            state.checkpointCourse={hudHistory:history,reloaded:await hud(),checkpointAudio};
            if(shape){
                // 既存の配置はスポーン位置の足元にある。通常の入力で下がり、一人称の腕の横から撮影する。
                await tap("n");
                await waitForCourse("Checkpoints 0/2");
                async function moveForInspection(letter, targetDistance){
                    const code="Key"+letter.toUpperCase(), args={key:letter,code,windowsVirtualKeyCode:letter.toUpperCase().charCodeAt(0)};
                    const before=await drawPositions();
                    await send("Input.dispatchKeyEvent",{type:"rawKeyDown",...args});
                    try{
                        for(let sample=0;sample<40;sample++){
                            await delay(75);
                            const moved=matchingMove(shifts(before,await drawPositions()));
                            if(moved&&length(moved)>=targetDistance)break;
                        }
                    }finally{await send("Input.dispatchKeyEvent",{type:"keyUp",...args});}
                }
                await moveForInspection("s",4);
                await moveForInspection("a",1.3);
                await delay(200);
                const observed=await read("({geometry:gameProbe.meshGeometry, instances:gameProbe.meshInstances})");
                state.verifiedMesh.inspection=matchingMeshPlacements(observed.geometry,observed.instances);
                const inspection=await send("Page.captureScreenshot",{format:"png"});
                await writeFile(path.join(profile,"mesh-inspection.png"),Buffer.from(inspection.data,"base64"));
                await tap("l");
                await waitForCourse("Exit reached");
            }
        }
    }
    if(crossFrame){
        const first=crossFrameVelocities.get("00000000-0000-5000-8000-000000000001");
        const second=crossFrameVelocities.get("00000000-0000-5000-8000-000000000042");
        if(first?.velocity!==0||second?.velocity!==-60||first.tick!==second.tick){
            throw Error("The cross-frame fixture did not transfer velocity in one tick: "+JSON.stringify([...crossFrameVelocities]));
        }
        state.crossFrameCollision={root:first,other:second};
    }
    if(fallback){
        for(let sample=0;sample<80&&!japaneseFontLoaded;sample++)await delay(100);
        if(!japaneseFontLoaded)throw Error("Skia did not load the bundled Japanese font with external HTTPS disabled.");
        state.localJapaneseFontLoaded=true;
        await delay(1500);
    }
    if(mode==="topdown"&&!pickup){
        const read=async expression=>(await send("Runtime.evaluate",{expression,returnByValue:true})).result.value;
        const phaseProfiles={};
        const phase=async name=>{
            if(!frameProfile){await read(`gameProbe.timing.phase=${JSON.stringify(name)}`);return;}
            const result=await read(`(() => {
                const previous=gameProbe.timing.phase;
                const ecs=window.aigeEcsProfile?.();
                gameProbe.timing.phase=${JSON.stringify(name)};
                return {previous,ecs};
            })()`);
            if(!result?.ecs)throw Error("--frame-profile requires CgeBrowserEcsProfiling=true in the published game.");
            phaseProfiles[result.previous]=result.ecs;
        };
        await phase("warmup");
        await delay(750);
        await phase("idle");
        await delay(1500);
        const before=await read("({...gameProbe})");
        if(!(before.worldGridCell>0))throw Error("TopDown did not submit the imported world grid to WebGPU.");
        // Mesh IDs persist when adding a marker changes draw order. Ambiguous IDs are excluded.
        const uniqueDraws=draws=>{
            const groups=Map.groupBy(draws,draw=>draw.mesh);
            return new Map([...groups].filter(([,items])=>items.length===1).map(([id,[draw]])=>[id,draw.position]));
        };
        const initial=uniqueDraws(before.draws);
        const displacement=(start,end)=>Math.hypot(...end.map((value,index)=>value-start[index]));
        const [width,height]=await read("[innerWidth,innerHeight]");
        const at={x:Math.round(width*.62),y:Math.round(height*.54),button:"left",clickCount:1};
        const heldAt={...at,x:Math.round(width*.52),y:Math.round(height*.49)};
        const movedDuringHold=new Map();
        await phase("hold");
        await send("Input.dispatchMouseEvent",{type:"mousePressed",buttons:1,...heldAt});
        try {
            for(let sample=0;sample<10;sample++){
                await delay(150);
                for(const [mesh,position] of uniqueDraws(await read("gameProbe.draws"))){
                    if(!initial.has(mesh))continue;
                    const distance=displacement(initial.get(mesh),position);
                    if(distance>.05)movedDuringHold.set(mesh,Math.max(distance,movedDuringHold.get(mesh)??0));
                }
            }
        } finally {
            await send("Input.dispatchMouseEvent",{type:"mouseReleased",buttons:0,...heldAt});
        }
        if(movedDuringHold.size===0)throw Error("TopDown did not move a tracked mesh during the long press");
        const beforeClick=await read("gameProbe.draws");
        const clickOrigin=uniqueDraws(beforeClick);
        const existingMeshes=new Set(beforeClick.map(draw=>draw.mesh));
        await phase("click");
        await send("Input.dispatchMouseEvent",{type:"mousePressed",buttons:1,...at});
        await delay(40);
        await send("Input.dispatchMouseEvent",{type:"mouseReleased",buttons:0,...at});
        let markerMeshes=[],movingMesh,distance=0;
        for(let sample=0;sample<25;sample++){
            await delay(160);
            const draws=await read("gameProbe.draws");
            markerMeshes=draws.filter(draw=>!existingMeshes.has(draw.mesh)).map(draw=>draw.mesh);
            for(const [mesh,position] of uniqueDraws(draws)){
                if(!movedDuringHold.has(mesh)||!clickOrigin.has(mesh))continue;
                const moved=displacement(clickOrigin.get(mesh),position);
                if(moved>distance){distance=moved;movingMesh=mesh;}
            }
            if(distance>.05&&markerMeshes.length>0)break;
        }
        await phase("afterClick");
        await delay(1500);
        if(frameProfile)await phase("captured");
        const {timing,frames,meshDraws,lastDraws,maxDraws}=await read(`(() => {
            const {timing,frames,meshDraws,lastDraws,maxDraws}=gameProbe;
            return {timing,frames,meshDraws,lastDraws,maxDraws};
        })()`);
        await writeFile(path.join(profile,"timing.json"),JSON.stringify(timing,null,2));
        if(frameProfile){
            await writeFile(path.join(profile,"ecs-phases.json"),JSON.stringify(phaseProfiles,null,2));
            if(!phaseProfiles.hold?.frames||!phaseProfiles.afterClick?.frames||
                !timing.frames.some(frame=>frame.phase==="afterClick"&&frame.drawCpuMilliseconds>0)){
                throw Error("The profiler did not capture game updates and browser draw work after input.");
            }
        }
        if(frames<=state.frames||!timing.frames.some(frame=>frame.phase==="afterClick")){
            throw Error("The TopDown test did not capture frames after click-to-move.");
        }
        Object.assign(state,{frames,meshDraws,lastDraws,maxDraws});
        const percentile=(values,p)=>values.toSorted((a,b)=>a-b)[Math.ceil(values.length*p)-1];
        state.timingByPhase=Object.fromEntries([...Map.groupBy(timing.frames,frame=>frame.phase)].map(([name,frames])=>{
            const intervals=frames.map(frame=>frame.elapsed).filter(ms=>ms>0);
            const advances=frames.map(frame=>frame.advanceMilliseconds);
            return [name,{frames:frames.length,p50IntervalMs:percentile(intervals,.5),p95IntervalMs:percentile(intervals,.95),
                maxIntervalMs:intervals.length?Math.max(...intervals):undefined,p95AdvanceMs:percentile(advances,.95),
                warnings:timing.warnings.filter(warning=>warning.phase===name).length}];
        }));
        const timingWarnings=consoleErrors.filter(message=>message.startsWith("CGE-FIXED-TICK-OVERRUN "));
        if(distance<=.05||markerMeshes.length===0||errors.length||consoleErrors.length!==timingWarnings.length){
            throw Error("TopDown click did not render a destination marker and move the same mesh as the long press: "+JSON.stringify({distance,markerMeshes,errors,consoleErrors}));
        }
        state.clickMove={mesh:movingMesh,holdDistance:movedDuringHold.get(movingMesh),distance,markerMeshes,timingWarnings};
        delete state.draws;
        delete state.timing;
    }
    if(pickup){
        const read=async expression=>(await send("Runtime.evaluate",{expression,returnByValue:true})).result.value;
        async function waitForHud(matches){
            for(let sample=0;sample<100;sample++){
                const hud=await read('document.querySelector("#screen-text")?.textContent??""');
                if(hud&&matches(hud))return hud;
                await delay(100);
            }
            throw Error("Expected screen did not render: "+await read('document.querySelector("#screen-text")?.textContent')+
                (standardGamepad?"; gamepad "+JSON.stringify(await read("gameProbe.padStatus")):""));
        }
        async function key(key,code,windowsVirtualKeyCode){
            const data={key,code,windowsVirtualKeyCode};
            await send("Input.dispatchKeyEvent",{type:"rawKeyDown",...data});
            await delay(150);
            await send("Input.dispatchKeyEvent",{type:"keyUp",...data});
        }
        async function touch(duration){
            await send("Input.dispatchTouchEvent",{type:"touchStart",touchPoints:[{x:640,y:360}]});
            await delay(duration);
            await send("Input.dispatchTouchEvent",{type:"touchEnd",touchPoints:[]});
        }
        const title=await waitForHud(hud=>hud.startsWith("TopDown Pickup\nScore  0\n"));
        await touch(950);
        const settings=await waitForHud(hud=>hud.startsWith("Settings\nPickup sound on"));
        await touch(120);
        const muted=await waitForHud(hud=>hud.startsWith("Settings\nPickup sound off"));
        const mutedSave=await read('localStorage.getItem("aige-game:/topdown-pickup")');
        if(mutedSave!=="lAIAAMM=")throw Error("Touch did not save the muted setting: "+mutedSave);
        await touch(950);
        await waitForHud(hud=>hud===title);
        await send("Page.reload");
        await waitForHud(hud=>hud===title);
        await touch(950);
        await waitForHud(hud=>hud===muted);
        const mutedImage=await send("Page.captureScreenshot",{format:"png"});
        await writeFile(path.join(profile,"pickup-settings.png"),Buffer.from(mutedImage.data,"base64"));
        await touch(120);
        await waitForHud(hud=>hud===settings);
        await touch(950);
        await waitForHud(hud=>hud===title);
        await touch(120);
        const before=await waitForHud(hud=>hud.startsWith("Score  0\n"));
        const at={x:346,y:389,button:"left",clickCount:1};
        const firstMovementEvent=touchMove?await read("gameProbe.input?.length??0"):0;
        if(touchMove)await send("Input.dispatchTouchEvent",{type:"touchStart",touchPoints:[{x:at.x,y:at.y}]});
        else await send("Input.dispatchMouseEvent",{type:"mousePressed",buttons:1,...at});
        let acquired;
        try{acquired=await waitForHud(hud=>hud.startsWith("Results\nScore  35\n"));}
        finally{
            if(touchMove)await send("Input.dispatchTouchEvent",{type:"touchEnd",touchPoints:[]});
            else await send("Input.dispatchMouseEvent",{type:"mouseReleased",buttons:0,...at});
        }
        if(touchMove){
            const input=await read(`gameProbe.input?.slice(${firstMovementEvent})??[]`);
            if(!input.some(([type,,tag,pointer])=>type==="pointerdown"&&tag==="CANVAS"&&pointer==="touch")){
                throw Error("The game canvas did not receive a touch pointer: "+JSON.stringify(input));
            }
        }
        await delay(200);
        await waitForHud(hud=>hud===acquired);
        const [saved,sounds]=await read('[localStorage.getItem("aige-game:/topdown-pickup"),gameProbe.sounds]');
        const pickupSounds=sounds.filter(sound=>sound.volume===1&&sound.pan===0);
        if(saved!=="lAIjA8I="||pickupSounds.length!==2||pickupSounds[0].id!==pickupSounds[1].id){
            throw Error("Expected two starts of the pickup sound and the saved progress: "+JSON.stringify({saved,sounds}));
        }
        if(touchMove)await touch(120);
        else await key("Enter","Enter",13);
        await waitForHud(hud=>hud.startsWith("Score  35\n"));
        await send("Page.reload");
        await delay(500);
        const restored=await waitForHud(hud=>hud.startsWith("TopDown Pickup\nScore  35\n"));
        const after=await read('localStorage.getItem("aige-game:/topdown-pickup")');
        if(after!==saved)throw Error("Reload changed the saved progress.");
        state.pickup={title,settings,muted,mutedSave,before,acquired,restored,saved,movementInput:touchMove?"touch":"mouse",
            soundStarts:sounds.length,pickupSoundStarts:pickupSounds.length};
        if(standardGamepad){
            const setPad=(button=-1,x=0)=>read(`gameProbe.pad={index:0,connected:true,mapping:"standard",
                axes:[${x},0,0,0],buttons:Array.from({length:17},(_,index)=>({pressed:index===${button},value:index===${button}?1:0}))}; true`);
            async function press(button,matches){
                await setPad(button);
                try{return await waitForHud(matches);}
                finally{await setPad();await delay(250);}
            }
            const padSettings=await press(2,hud=>hud.startsWith("Settings\n"));
            const padMuted=await press(3,hud=>hud.startsWith("Settings\nPickup sound off"));
            await press(2,hud=>hud===restored);
            await press(0,hud=>hud.startsWith("Score  35\n"));
            const initial=await read("gameProbe.draws");
            await setPad(-1,0.8);
            await delay(950);
            const moved=await read("gameProbe.draws");
            const shifted=moved.filter((draw,index)=>initial[index]?.mesh===draw.mesh&&
                Math.hypot(...draw.position.map((value,axis)=>value-initial[index].position[axis]))>.1).length;
            if(shifted<10)throw Error("The gamepad did not move the follow camera through the level: "+shifted);
            const paused=await press(9,hud=>hud.includes("\nPaused\n"));
            await press(9,hud=>hud.startsWith("Score  35\n")&&!hud.includes("\nPaused\n"));
            await read("gameProbe.pad=null; true");
            state.gamepad={settings:padSettings,muted:padMuted,shiftedDraws:shifted,paused};
        }
    }
    if(editScene){
        state.sceneEdit=await verifyBrowserScene(send,profile);
    }else if(mode==="studio"){
        const markdown=await send("Runtime.evaluate",{awaitPromise:true,returnByValue:true,expression:`(async()=>{
            const files=await import("/studio-storage.js");
            const path="StudioProbe/GameDesign.md";
            const text="# 仕様";
            const revision=await files.saveText(path,text,null);
            const document=JSON.parse(await files.readText(path));
            const paths=JSON.parse(await files.listFiles());
            return document.text===text&&document.revision===revision&&paths.includes(path);
        })()`});
        if(markdown.result.value!==true){
            throw Error("Studio Markdown storage failed: "+JSON.stringify(markdown.exceptionDetails));
        }
        state.markdownRoundTrip=true;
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
    if(virtualShadowOrder){
        const result=await send("Runtime.evaluate",{expression:"gameProbe.shadowFrames",returnByValue:true});
        const frames=result.result.value??[];
        await writeFile(path.join(profile,"shadow-pages.json"),JSON.stringify(frames,null,2));
        const moving=frames.filter(row=>["hold","click","afterClick"].includes(row.phase));
        const mixed=moving.filter(row=>row.sequence.includes("outer")&&row.sequence.includes("detail"));
        const outOfOrder=mixed.filter(row=>row.sequence.lastIndexOf("detail")>row.sequence.indexOf("outer"));
        state.shadowPages={movingFrames:moving.length,mixedFrames:mixed.length,
            detailFirstMixedFrames:mixed.length-outOfOrder.length};
        delete state.shadowFrames;
        if(!moving.some(row=>row.sequence.includes("detail")))throw Error("No detail pages drawn during TopDown input.");
        if(outOfOrder.length)throw Error("Outer pages consumed detail-page budget: "+JSON.stringify(outOfOrder));
    }
    if(fbxPlayback){
        // The verification cube is at R=3, U=5, F=0 in the default TopDown camera.
        // Compare the bright face's silhouette so exposure and shadow changes alone cannot pass.
        const samples=[];
        for(let index=0;index<5;index++){
            const {data}=await send("Page.captureScreenshot",{format:"png"});
            await writeFile(path.join(profile,`fbx-${index}.png`),Buffer.from(data,"base64"));
            const result=await send("Runtime.evaluate",{awaitPromise:true,returnByValue:true,expression:`(async()=>{
                const image=await createImageBitmap(await (await fetch("data:image/png;base64,${data}")).blob());
                const canvas=new OffscreenCanvas(1280,720);
                const context=canvas.getContext("2d");
                context.drawImage(image,0,0);
                image.close();
                const {data:pixels}=context.getImageData(690,0,410,325);
                let count=0,left=410,right=-1,bottom=-1,shadowCount=0,shadowY=0;
                for(let y=0;y<325;y++)for(let x=0;x<410;x++){
                    const offset=(y*410+x)*4;
                    const r=pixels[offset],g=pixels[offset+1],b=pixels[offset+2];
                    if((r>=215&&g>=215&&b>=215)||(r>=190&&r>g+45&&r>b+45)){
                        count++;left=Math.min(left,x);right=Math.max(right,x);bottom=y;
                    }
                    if(x>=210&&x<385&&y>=140&&r<75&&g<75&&b<95){
                        shadowCount++;shadowY+=y;
                    }
                }
                return {count,left,right,bottom,shadowCount,shadowCenterY:shadowCount?shadowY/shadowCount:0};
            })()`});
            if(result.exceptionDetails)throw Error("Could not read the FBX playback snapshot.");
            samples.push(result.result.value);
            await delay(175);
        }
        const maxDisplacement=Math.max(...["left","right","bottom"].map(key=>
            Math.max(...samples.map(sample=>sample[key]))-Math.min(...samples.map(sample=>sample[key]))));
        const byHeight=[...samples].sort((a,b)=>a.bottom-b.bottom);
        const shadowDisplacement=byHeight.at(-1).shadowCenterY-byHeight[0].shadowCenterY;
        const compute=await send("Runtime.evaluate",{expression:"gameProbe.skinningPasses",returnByValue:true});
        state.fbxPlayback={distinctJointTranslations:fbxJointTranslations.size,skinningPasses:compute.result.value,
            samples,maxDisplacement,shadowDisplacement,errors,consoleErrors};
        await writeFile(path.join(profile,"fbx-playback.json"),JSON.stringify(state.fbxPlayback,null,2));
        if(fbxJointTranslations.size<3||samples.some(sample=>sample.count<1000||sample.shadowCount<200)||
            maxDisplacement<8||shadowDisplacement<8||errors.length){
            throw Error("FBX playback did not move both the rendered mesh and its shadow: "+JSON.stringify({
                ...state.fbxPlayback,profile}));
        }
    }
    const image=await send("Page.captureScreenshot",{format:"png"});
    await writeFile(path.join(profile,"frame.png"),Buffer.from(image.data,"base64"));
    console.log(JSON.stringify({state,profile}));
    await send("Browser.close").catch(()=>{});
} finally {
    ws?.close();child.kill();server.close();
}
