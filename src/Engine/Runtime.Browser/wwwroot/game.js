import { dotnet } from "./_framework/dotnet.js";
import { createEffects } from "./effects.js";
import { createScreen } from "./screen.js";

const canvas = document.querySelector("canvas");
const status = document.querySelector("output");
const headerSize=32, drawStride=49, uniformFloats=60;
const virtualUniformFloats=92, shadowUniformBytes=128, virtualPageHeader=19;
const dot=(a,b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2];
const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
function meshBounds(data) {
    const vertices=new Float32Array(data.buffer,data.byteOffset,data.byteLength/4);
    const min=[Infinity,Infinity,Infinity],max=[-Infinity,-Infinity,-Infinity];
    for(let i=0;i<vertices.length;i+=6) {
        for(let axis=0;axis<3;axis++){
            min[axis]=Math.min(min[axis],vertices[i+axis]);
            max[axis]=Math.max(max[axis],vertices[i+axis]);
        }
    }
    return {center:min.map((value,i)=>(value+max[i])*.5),extent:min.map((value,i)=>(max[i]-value)*.5)};
}
function projectShadow(frame,meshes,uniforms) {
    uniforms[16]=-1;
    if(!(frame[10]>=0) || frame.length<=headerSize) return false;
    const forward=[-frame[3],-frame[4],-frame[5]];
    const worldUp=frame.subarray(11,14);
    const seed=Math.abs(dot(worldUp,forward))<.95 ? worldUp : frame.subarray(14,17);
    const perpendicular=cross(seed,forward);
    const length=Math.hypot(...perpendicular);
    const right=perpendicular.map(value=>value/length);
    const axes=[right,cross(forward,right),forward];
    const low=[Infinity,Infinity,Infinity],high=[-Infinity,-Infinity,-Infinity];
    let hasCaster=false;
    for(let i=headerSize;i<frame.length;i+=drawStride){
        const {center,extent}=meshes.get(frame[i]).bounds;
        const pose=frame.subarray(i+1,i+17);
        hasCaster||=frame[i+drawStride-1]>0;
        for(let axis=0;axis<3;axis++){
            const direction=axes[axis];
            const x=dot(pose.subarray(0,3),direction);
            const y=dot(pose.subarray(4,7),direction);
            const z=dot(pose.subarray(8,11),direction);
            const middle=dot(pose.subarray(12,15),direction)+center[0]*x+center[1]*y+center[2]*z;
            const radius=extent[0]*Math.abs(x)+extent[1]*Math.abs(y)+extent[2]*Math.abs(z);
            low[axis]=Math.min(low[axis],middle-radius);
            high[axis]=Math.max(high[axis],middle+radius);
        }
    }
    if(!hasCaster) return false;
    // シャドウマップの端でもフィルターが参照できるように余白を足す。
    for(let axis=0;axis<3;axis++){
        const span=high[axis]-low[axis]+2;
        const scale=(axis===2?1:2)/span;
        for(let component=0;component<3;component++) uniforms[component*4+axis]=axes[axis][component]*scale;
        uniforms[12+axis]=axis===2?(1-low[axis])*scale:-(low[axis]+high[axis])/span;
    }
    uniforms[15]=1;
    uniforms[16]=frame[10]/(high[2]-low[2]+2);
    return true;
}
async function start() {
    const adapter = await navigator.gpu?.requestAdapter();
    if (!adapter) throw new Error("このブラウザーでは WebGPU アダプターを利用できません。HTTPS または localhost で開いてください。");
    const device = await adapter.requestDevice();
    const surface = canvas.getContext("webgpu");
    const format = navigator.gpu.getPreferredCanvasFormat();
    surface.configure({device, format, alphaMode: "opaque"});
    // ブラウザー版 Studio の「実行」では、ゲームを始める前に、変わったメソッドだけを当てる。
    const live=globalThis.aigeLive;
    if(live) dotnet.withEnvironmentVariable("DOTNET_MODIFIABLE_ASSEMBLIES","debug");
    const runtime = await dotnet.create();
    if(live) await live.prepare(runtime);
    // ゲーム本体を読むと、その生成コードがループの作り方を Engine へ登録する。呼ぶ入口は Engine が持つ。
    await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    const api = (await runtime.getAssemblyExports("Engine.dll")).AIGameEngine.Runtime.Browser.BrowserGame;
    const module = device.createShaderModule({code: await (await fetch("./scene.wgsl")).text()});
    const objectLayout=device.createBindGroupLayout({entries:[{binding:0,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{}}]});
    const shadowUniform={binding:0,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{}};
    const shadowWriteLayout=device.createBindGroupLayout({entries:[{
        ...shadowUniform,buffer:{hasDynamicOffset:true,minBindingSize:shadowUniformBytes}
    }]});
    const shadowReadLayout=device.createBindGroupLayout({entries:[
        shadowUniform,{binding:1,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:"depth"}},
        {binding:2,visibility:GPUShaderStage.FRAGMENT,sampler:{type:"comparison"}},
        {binding:3,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{}},
        {binding:4,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:"depth"}},
    ]});
    const occlusionLayout=device.createBindGroupLayout({entries:[
        {binding:0,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:"depth"}},
        {binding:1,visibility:GPUShaderStage.FRAGMENT,buffer:{type:"uniform"}},
    ]});
    const geometry = await device.createRenderPipelineAsync({
        layout:device.createPipelineLayout({bindGroupLayouts:[objectLayout,shadowReadLayout,occlusionLayout]}),
        vertex:{module,entryPoint:"vertex",buffers:[{arrayStride:24,attributes:[
            {shaderLocation:0,format:"float32x3",offset:0},{shaderLocation:1,format:"float32x3",offset:12}]}]},
        fragment:{module,entryPoint:"fragment",targets:[{format:"rgba16float"}]},
        primitive:{topology:"triangle-list"},depthStencil:{format:"depth24plus",depthCompare:"less",depthWriteEnabled:true}
    });
    const receiverPipeline=await device.createRenderPipelineAsync({
        layout:device.createPipelineLayout({bindGroupLayouts:[objectLayout]}),
        vertex:{module,entryPoint:"receiver_vertex",buffers:[{arrayStride:24,attributes:[{shaderLocation:0,format:"float32x3",offset:0}]}]},
        fragment:{module,entryPoint:"receiver_fragment",targets:[]},
        primitive:{topology:"triangle-list"},depthStencil:{format:"depth24plus",depthCompare:"less",depthWriteEnabled:true},
    });
    const occlusionBuffer=device.createBuffer({label:"aige-ambient-occlusion",size:16,
        usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const occlusionData=new Float32Array(4);
    const inactiveReceiver=device.createTexture({size:[1,1],format:"depth24plus",usage:GPUTextureUsage.TEXTURE_BINDING});
    function bindReceiver(view){
        return device.createBindGroup({layout:occlusionLayout,
            entries:[{binding:0,resource:view},{binding:1,resource:{buffer:occlusionBuffer}}]});
    }
    const inactiveOcclusion=bindReceiver(inactiveReceiver.createView());
    let receiverDepth,receiverView,occlusionGroup=inactiveOcclusion;
    const shadowPipeline=await device.createRenderPipelineAsync({
        layout:device.createPipelineLayout({bindGroupLayouts:[objectLayout,shadowWriteLayout]}),
        vertex:{module,entryPoint:"shadow_vertex",buffers:[{arrayStride:24,attributes:[{shaderLocation:0,format:"float32x3",offset:0}]}]},
        fragment:{module,entryPoint:"shadow_fragment",targets:[]},
        primitive:{topology:"triangle-list"},depthStencil:{format:"depth24plus",depthCompare:"less",depthWriteEnabled:true},
    });
    const shadowSize=1024;
    const shadowTexture=device.createTexture({size:[shadowSize,shadowSize],format:"depth24plus",
        usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
    const shadowView=shadowTexture.createView();
    const shadowBuffer=device.createBuffer({label:"aige-shadow-camera",size:shadowUniformBytes,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const atlasSize=api.ShadowAtlasSize(),tileSize=api.ShadowTileSize(),pageCapacity=api.ShadowPageCapacity();
    const stride=Math.ceil(shadowUniformBytes/device.limits.minUniformBufferOffsetAlignment)*device.limits.minUniformBufferOffsetAlignment;
    const virtualProjectionBuffer=device.createBuffer({label:"aige-virtual-shadow-projections",size:pageCapacity*stride,
        usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const virtualMatrices=new Float32Array(pageCapacity*stride/4);
    const virtualTable=device.createBuffer({label:"aige-virtual-shadow-table",size:virtualUniformFloats*4,
        usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const virtualOff=new Float32Array(virtualUniformFloats);
    virtualOff[16]=-1;
    virtualOff[22]=-1;
    const atlas=device.createTexture({label:"aige-virtual-shadow-atlas",size:[atlasSize,atlasSize],format:"depth24plus",
        usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
    const atlasView=atlas.createView();
    const clearTile=await device.createRenderPipelineAsync({
        layout:"auto",vertex:{module,entryPoint:"virtual_clear"},
        depthStencil:{format:"depth24plus",depthCompare:"always",depthWriteEnabled:true}
    });
    let atlasInitialized=false;
    const shadowData=new Float32Array(shadowUniformBytes/4);
    const shadowEntry={binding:0,resource:{buffer:shadowBuffer}};
    const shadowWrite=device.createBindGroup({layout:shadowWriteLayout,entries:[{binding:0,resource:{buffer:shadowBuffer,size:shadowUniformBytes}}]});
    const virtualWrite=device.createBindGroup({layout:shadowWriteLayout,entries:[
        {binding:0,resource:{buffer:virtualProjectionBuffer,size:shadowUniformBytes}},
    ]});
    const shadowRead=device.createBindGroup({layout:shadowReadLayout,entries:[
        shadowEntry,{binding:1,resource:shadowView},
        {binding:2,resource:device.createSampler({compare:"less-equal",minFilter:"linear",magFilter:"linear"})},
        {binding:3,resource:{buffer:virtualTable}},{binding:4,resource:atlasView},
    ]});
    const present = await device.createRenderPipelineAsync({layout:"auto",vertex:{module,entryPoint:"screen"},
        fragment:{module,entryPoint:"display",targets:[{format}]},primitive:{topology:"triangle-list"}});
    const [meterPipeline,adaptPipeline]=await Promise.all(["meterExposure","adaptExposure"].map(entryPoint=>
        device.createComputePipelineAsync({layout:"auto",compute:{module,entryPoint}})));
    const exposureBins=device.createBuffer({label:"aige-exposure-bins",size:256,usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
    const exposureState=device.createBuffer({label:"aige-exposure-state",size:16,usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
    const exposureParams=device.createBuffer({label:"aige-exposure-parameters",size:48,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const exposureData=new Float32Array(12);
    let exposureSettings=new Float32Array(9);
    const neutralExposure=new Float32Array([0,1,0,0]);
    device.queue.writeBuffer(exposureState,0,neutralExposure);
    const binsEntry={binding:4,resource:{buffer:exposureBins}};
    const paramsEntry={binding:5,resource:{buffer:exposureParams}};
    const adaptGroup=device.createBindGroup({layout:adaptPipeline.getBindGroupLayout(0),
        entries:[binsEntry,paramsEntry,{binding:6,resource:{buffer:exposureState}}]});
    const skyPipeline=await device.createRenderPipelineAsync({layout:"auto",vertex:{module,entryPoint:"screen"},
        fragment:{module,entryPoint:"sky",targets:[{format:"rgba16float"}]},primitive:{topology:"triangle-list"},
        depthStencil:{format:"depth24plus",depthCompare:"always",depthWriteEnabled:false}});
    const environmentBuffer=device.createBuffer({label:"aige-environment",size:48,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const environmentEntry={binding:2,resource:{buffer:environmentBuffer}};
    const skyGroup=device.createBindGroup({layout:skyPipeline.getBindGroupLayout(0),entries:[environmentEntry]});
    const environmentData=new Float32Array(12);
    const effects=await createEffects(device,api);
    const screen=await createScreen(device,api,format);
    const meshes = new Map(), objects = [];
    // 画面に出す画像と、明るさを測る画像の組。粒があるときは、粒を合わせた後の画像を使う。
    let hdr, depth, plain, mixed, previous, active = true, frames=0, metering=false;
    // 粗く描くときの大きさ（使わないときは null）と、実際に描く大きさ。
    let pixel=null, renderWidth=0, renderHeight=0;
    // C# に知らせた画面の大きさと細かさ。画面の絵を読み返せる設定にしたか。
    let surfaceSize="", canReadSurface=false;
    function outputLayout(){
        if(!pixel) return null;
        const scale=Math.max(1,Math.min(Math.floor(canvas.width/pixel.width),Math.floor(canvas.height/pixel.height)));
        return {scale,x:Math.trunc((canvas.width-pixel.width*scale)/2),y:Math.trunc((canvas.height-pixel.height*scale)/2)};
    }
    let audio, audioEnabled=false;
    const soundBuffers=new Map();
    let playing=0;
    function prepareAudio(){
        if(audio||!globalThis.AudioContext)return;
        try{audio=new AudioContext();}
        catch(error){console.warn("CGE-AUDIO-DEVICE-ERROR",error);}
    }
    function unlockAudio(){
        audioEnabled=true;
        prepareAudio();
        if(audio?.state==="suspended")audio.resume().catch(error=>console.warn("CGE-AUDIO-DEVICE-ERROR",error));
    }
    globalThis.aigeGamePlaySound=(id,pcm,rate,channels,volume,pan)=>{
        if(!audioEnabled||audio?.state!=="running"||playing>=16)return false;
        let buffer=soundBuffers.get(id);
        if(!buffer){
            if(!pcm)return false;
            const samples=new DataView(pcm.buffer,pcm.byteOffset,pcm.byteLength);
            buffer=audio.createBuffer(channels,pcm.byteLength/2/channels,rate);
            for(let channel=0;channel<channels;channel++){
                const output=buffer.getChannelData(channel);
                for(let frame=0;frame<output.length;frame++)output[frame]=samples.getInt16((frame*channels+channel)*2,true)/32768;
            }
            soundBuffers.set(id,buffer);
        }
        const source=audio.createBufferSource(),gain=audio.createGain(),balance=audio.createStereoPanner();
        source.buffer=buffer;
        gain.gain.value=volume;
        balance.pan.value=pan;
        source.connect(gain).connect(balance).connect(audio.destination);
        source.addEventListener("ended",()=>{playing--;source.disconnect();gain.disconnect();balance.disconnect();},{once:true});
        source.start();
        playing++;
        return true;
    };
    function resize() {
        const width=Math.min(device.limits.maxTextureDimension2D,Math.max(1,Math.round(canvas.clientWidth*devicePixelRatio)));
        const height=Math.min(device.limits.maxTextureDimension2D,Math.max(1,Math.round(canvas.clientHeight*devicePixelRatio)));
        const nextWidth=pixel?pixel.width:width,nextHeight=pixel?pixel.height:height;
        if(canvas.width!==width || canvas.height!==height){canvas.width=width;canvas.height=height;}
        // 画面の UI と指す場所は、粗く描く時も、画面全体の大きさで数える。
        const size=`${width}x${height}x${devicePixelRatio}`;
        if(size!==surfaceSize){surfaceSize=size;api.Resize(width,height,devicePixelRatio);}
        if(hdr && renderWidth===nextWidth && renderHeight===nextHeight) return;
        renderWidth=nextWidth;renderHeight=nextHeight;hdr?.destroy();depth?.destroy();
        hdr=device.createTexture({size:[renderWidth,renderHeight],format:"rgba16float",usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
        depth=device.createTexture({size:[renderWidth,renderHeight],format:"depth24plus",usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
        plain=bindImage(hdr);
        mixed=undefined;
    }
    function bindImage(image) {
        const hdrEntry={binding:1,resource:image.createView()};
        return {image,
            blit:device.createBindGroup({layout:present.getBindGroupLayout(0),entries:[hdrEntry,environmentEntry,{binding:3,resource:{buffer:exposureState}}]}),
            meter:device.createBindGroup({layout:meterPipeline.getBindGroupLayout(0),entries:[hdrEntry,binsEntry,paramsEntry]})};
    }
    function updateExposure(encoder,enabled,elapsed,meterGroup) {
        if(!enabled){
            if(metering) device.queue.writeBuffer(exposureState,0,neutralExposure);
            metering=false;
            return;
        }
        const bytes=api.ExposureMetering();
        const settings=new Float32Array(bytes.buffer,bytes.byteOffset,9);
        if(!metering||settings.some((value,index)=>value!==exposureSettings[index])){
            device.queue.writeBuffer(exposureState,0,neutralExposure);
        }
        metering=true;
        exposureSettings=settings.slice();
        exposureData.set(settings.subarray(0,6));
        exposureData.set(settings.subarray(6),8);
        exposureData[6]=elapsed/1000;
        device.queue.writeBuffer(exposureParams,0,exposureData);
        encoder.clearBuffer(exposureBins);
        const meter=encoder.beginComputePass({label:"aige-exposure-histogram"});
        meter.setPipeline(meterPipeline);
        meter.setBindGroup(0,meterGroup);
        meter.dispatchWorkgroups(Math.ceil(Math.min(renderWidth,256)/8),Math.ceil(Math.min(renderHeight,256)/8));
        meter.end();
        const adapt=encoder.beginComputePass({label:"aige-exposure-adapt"});
        adapt.setPipeline(adaptPipeline);
        adapt.setBindGroup(0,adaptGroup);
        adapt.dispatchWorkgroups(1);
        adapt.end();
    }
    function updateOcclusion(){
        const packet=api.AmbientOcclusion();
        const values=new Float32Array(packet.buffer,packet.byteOffset,packet.byteLength/4);
        const intensity=values[0]??0,radius=values[1]??0;
        if(intensity!==occlusionData[0]||radius!==occlusionData[1]){
            occlusionData[0]=intensity;occlusionData[1]=radius;
            device.queue.writeBuffer(occlusionBuffer,0,occlusionData);
        }
        if(intensity===0){
            receiverDepth?.destroy();
            receiverDepth=receiverView=undefined;
            occlusionGroup=inactiveOcclusion;
            return;
        }
        const width=Math.ceil(renderWidth/2),height=Math.ceil(renderHeight/2);
        if(receiverDepth?.width===width&&receiverDepth.height===height)return;
        receiverDepth?.destroy();
        receiverDepth=device.createTexture({size:[width,height],format:"depth24plus",
            usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
        receiverView=receiverDepth.createView();
        occlusionGroup=bindReceiver(receiverView);
    }
    function stop(message) {
        if(!active) return;
        active=false;api.Stop();
        delete globalThis.aigeGamePlaySound;
        effects.destroy();
        screen.destroy();
        soundBuffers.clear();
        audio?.close().catch(error=>console.warn("CGE-AUDIO-DEVICE-ERROR",error));
        exposureBins.destroy();exposureState.destroy();exposureParams.destroy();
        receiverDepth?.destroy();inactiveReceiver.destroy();occlusionBuffer.destroy();
        atlas.destroy();virtualProjectionBuffer.destroy();virtualTable.destroy();
        if(message) status.textContent=message;
    }
    function renderVirtualShadows(encoder,frame,enabled) {
        const scaleX=Math.hypot(shadowData[0],shadowData[4],shadowData[8]);
        const scaleY=Math.hypot(shadowData[1],shadowData[5],shadowData[9]);
        const coarseTexelMeters=2/(shadowSize*Math.max(scaleX,scaleY));
        const bytes=enabled?api.ShadowPagesForViewport(renderWidth,renderHeight,coarseTexelMeters):null;
        if(!bytes?.length){
            device.queue.writeBuffer(virtualTable,0,virtualOff);
            return;
        }
        const plan=new Float32Array(bytes.buffer,bytes.byteOffset,bytes.byteLength/4);
        device.queue.writeBuffer(virtualTable,0,plan.subarray(0,virtualUniformFloats));
        if(plan.length===virtualUniformFloats) return;
        let pageCount=0;
        for(let page=virtualUniformFloats;page<plan.length;page+=virtualPageHeader+plan[page+18]){
            virtualMatrices.set(plan.subarray(page,page+16),pageCount++*stride/4);
        }
        device.queue.writeBuffer(virtualProjectionBuffer,0,virtualMatrices.subarray(0,pageCount*stride/4));
        const shadows=encoder.beginRenderPass({label:"aige-virtual-shadow-pages",colorAttachments:[],depthStencilAttachment:{
            view:atlasView,depthLoadOp:atlasInitialized?"load":"clear",depthStoreOp:"store",depthClearValue:1
        }});
        let pageIndex=0;
        for(let page=virtualUniformFloats;page<plan.length;){
            const x=plan[page+16],y=plan[page+17],count=plan[page+18];
            shadows.setViewport(x,y,tileSize,tileSize,0,1);
            shadows.setScissorRect(x,y,tileSize,tileSize);
            // 既に描いた枠を保持したまま、今回更新する枠だけを消す。
            if(atlasInitialized){shadows.setPipeline(clearTile);shadows.draw(3);}
            shadows.setPipeline(shadowPipeline);
            shadows.setBindGroup(1,virtualWrite,[pageIndex++*stride]);
            page+=virtualPageHeader;
            for(let i=0;i<count;i++){
                const instance=plan[page++];
                const mesh=meshes.get(frame[headerSize+instance*drawStride]);
                shadows.setBindGroup(0,objects[instance].group);
                shadows.setVertexBuffer(0,mesh.vertexBuffer);
                shadows.setIndexBuffer(mesh.indexBuffer,mesh.indexFormat);
                shadows.drawIndexed(mesh.indexCount);
            }
        }
        shadows.end();
        atlasInitialized=true;
    }
    /** 3D の場面を hdr へ描く。画面に出す画像の組を返す。 */
    function drawScene(encoder,frame,elapsed) {
        updateOcclusion();
        // 正投影（縦に入る長さが 0 より大きい）では、奥行きで割らずに画面へ写す。
        const parallel=frame[28]>0;
        const y=parallel?2/frame[28]:1/Math.tan(frame[0]/2);
        for(let i=headerSize,instance=0;i<frame.length;i+=drawStride,instance++) {
            const id=frame[i];
            if(!meshes.has(id)){
                const vertices=api.MeshVertices(id);
                const packed=api.MeshIndices(id);
                const header=new Uint32Array(packed.buffer,packed.byteOffset,2);
                const indexFormat=header[0]===16?"uint16":"uint32";
                const indexCount=header[1];
                const indices=packed.subarray(8);
                const vertexBuffer=device.createBuffer({size:Math.max(4,vertices.byteLength),usage:GPUBufferUsage.VERTEX|GPUBufferUsage.COPY_DST});
                if(vertices.byteLength>0) device.queue.writeBuffer(vertexBuffer,0,vertices);
                const indexBuffer=device.createBuffer({size:Math.max(4,indices.byteLength),usage:GPUBufferUsage.INDEX|GPUBufferUsage.COPY_DST});
                if(indices.byteLength>0) device.queue.writeBuffer(indexBuffer,0,indices);
                meshes.set(id,{vertexBuffer,indexBuffer,indexFormat,indexCount,bounds:meshBounds(vertices)});
            }
            if(!objects[instance]){
                const buffer=device.createBuffer({label:"aige-object-"+instance,size:uniformFloats*4,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
                const group=device.createBindGroup({layout:objectLayout,entries:[{binding:0,resource:{buffer}}]});
                objects.push({buffer,group});
            }
            const uniforms=new Float32Array(uniformFloats);uniforms.set(frame.subarray(i+1,i+21));
            uniforms.set([y*renderHeight/renderWidth,y,frame[1],frame[2]],20);
            uniforms.set(frame.subarray(i+21,i+drawStride),24);
            uniforms.set(frame.subarray(3,10),52);
            uniforms[59]=parallel?1:0;
            device.queue.writeBuffer(objects[instance].buffer,0,uniforms);
        }
        const hasShadow=projectShadow(frame,meshes,shadowData);
        shadowData.set(frame.subarray(17,20),20);
        shadowData.set(frame.subarray(25,28),24);
        shadowData.set(frame.subarray(11,14),28);
        device.queue.writeBuffer(shadowBuffer,0,shadowData);
        environmentData.set(frame.subarray(20,24));
        environmentData[4]=frame[24]??0;
        // 空の色は光線の傾きで決まる。平行な光線は傾かない。
        environmentData[5]=frame.length&&!parallel?1/y:0;
        environmentData[6]=renderWidth;
        environmentData[7]=renderHeight;
        // 拡大の位置と倍率、色の段階数。倍率 0 は拡大しない。
        const layout=outputLayout();
        environmentData.set(layout?[layout.x,layout.y,layout.scale,pixel.levels]:[0,0,0,0],8);
        device.queue.writeBuffer(environmentBuffer,0,environmentData);
        const shown=effects.advance(encoder,y*renderHeight/renderWidth,y);
        if(hasShadow){
            const shadows=encoder.beginRenderPass({label:"aige-directional-shadows",colorAttachments:[],depthStencilAttachment:{
                view:shadowView,depthLoadOp:"clear",depthStoreOp:"store",depthClearValue:1}});
            shadows.setPipeline(shadowPipeline);
            shadows.setBindGroup(1,shadowWrite,[0]);
            for(let i=headerSize,instance=0;i<frame.length;i+=drawStride,instance++){
                if(frame[i+drawStride-1]===0) continue;
                const mesh=meshes.get(frame[i]);
                shadows.setBindGroup(0,objects[instance].group);
                shadows.setVertexBuffer(0,mesh.vertexBuffer);
                shadows.setIndexBuffer(mesh.indexBuffer,mesh.indexFormat);
                shadows.drawIndexed(mesh.indexCount);
            }
            shadows.end();
        }
        renderVirtualShadows(encoder,frame,hasShadow);
        if(receiverView){
            const receiver=encoder.beginRenderPass({label:"aige-ambient-receiver-depth",colorAttachments:[],depthStencilAttachment:{
                view:receiverView,depthLoadOp:"clear",depthStoreOp:"store",depthClearValue:1}});
            receiver.setPipeline(receiverPipeline);
            for(let i=headerSize,instance=0;i<frame.length;i+=drawStride,instance++){
                const mesh=meshes.get(frame[i]);
                receiver.setBindGroup(0,objects[instance].group);
                receiver.setVertexBuffer(0,mesh.vertexBuffer);
                receiver.setIndexBuffer(mesh.indexBuffer,mesh.indexFormat);
                receiver.drawIndexed(mesh.indexCount);
            }
            receiver.end();
        }
        const pass=encoder.beginRenderPass({colorAttachments:[{view:hdr.createView(),loadOp:"clear",storeOp:"store",clearValue:[3.84,4.64,5.6,0]}],
            depthStencilAttachment:{view:depth.createView(),depthLoadOp:"clear",depthStoreOp:shown.length?"store":"discard",depthClearValue:1}});
        if(environmentData[3]>0){
            pass.setPipeline(skyPipeline);
            pass.setBindGroup(0,skyGroup);
            pass.draw(3);
        }
        pass.setPipeline(geometry);
        pass.setBindGroup(1,shadowRead);
        pass.setBindGroup(2,occlusionGroup);
        for(let i=headerSize,instance=0;i<frame.length;i+=drawStride,instance++){
            const mesh=meshes.get(frame[i]);
            pass.setBindGroup(0,objects[instance].group);
            pass.setVertexBuffer(0,mesh.vertexBuffer);
            pass.setIndexBuffer(mesh.indexBuffer,mesh.indexFormat);
            pass.drawIndexed(mesh.indexCount);
        }
        pass.end();
        let final=plain;
        if(shown.length) {
            const image=effects.draw(encoder,shown,hdr,depth);
            if(mixed?.image!==image) mixed=bindImage(image);
            final=mixed;
        }
        updateExposure(encoder,frame[6]===1,elapsed,final.meter);
        return final;
    }
    function draw(time) {
        if(!active) return;
        try {
            resize();
            // 起動直後は、システムや GPU の初回の準備で間が空く。その分を早回しで取り戻さないように、上限を下げる。
            const elapsed=previous===undefined?0:Math.min(frames<30?100:1000,Math.max(0,time-previous));
            frames++;
            const bytes=api.Frame(Math.round(elapsed*1000));
            const frame=new Float32Array(bytes.buffer,bytes.byteOffset,bytes.byteLength/4);
            pixel=frame[29]>0&&frame[30]>0?{width:frame[29],height:frame[30],levels:frame[31]}:null;
            resize();
            const encoder=device.createCommandEncoder();
            const ui=screen.read();
            if(!canReadSurface&&ui.readsTarget){
                canReadSurface=true;
                surface.configure({device,format,alphaMode:"opaque",usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.COPY_SRC});
            }
            // ゲームを止める画面が開いている間は、取っておいた絵を敷くだけにして、3D を描かない。
            const final=ui.isShown?undefined:drawScene(encoder,frame,elapsed);
            const target=surface.getCurrentTexture();
            if(final){
                const output=encoder.beginRenderPass({colorAttachments:[{view:target.createView(),loadOp:"clear",storeOp:"store",clearValue:[0,0,0,1]}]});
                output.setPipeline(present);output.setBindGroup(0,final.blit);output.draw(3);output.end();
            }
            screen.draw(encoder,target);
            device.queue.submit([encoder.finish()]);
            // 初回の素材準備はゲーム内の経過時間に含めない。
            previous=previous===undefined?performance.now():time;
            status.textContent="";requestAnimationFrame(draw);
        }catch(error){stop(error.message);console.error(error);}
    }
    api.Start();
    prepareAudio();
    const held=new Set();
    window.addEventListener("keydown",e=>{if(active && !e.repeat){unlockAudio();held.add(e.keyCode);api.Key(e.keyCode,true);}});
    window.addEventListener("keyup",e=>{if(active){held.delete(e.keyCode);api.Key(e.keyCode,false);}});
    let pointer = null, isFinger = false;
    function point(e, button = -1) {
        const area = canvas.getBoundingClientRect();
        const x = (e.clientX - area.left) / area.width;
        const y = (e.clientY - area.top) / area.height;
        api.Point(x,y,x>=0&&x<1&&y>=0&&y<1,button,e.pointerType==="touch");
    }
    function cancelPointer() {
        if(pointer===null) return;
        pointer=null;
        api.Point(0,0,false,0,isFinger);
    }
    window.addEventListener("blur",()=>{
        if(!active) return;
        for(const key of held) api.Key(key,false);
        held.clear();
        cancelPointer();
    });
    canvas.addEventListener("contextmenu",e=>e.preventDefault());
    canvas.addEventListener("pointerdown",e=>{
        if(!active||!e.isPrimary) return;
        unlockAudio();
        if(e.button===2){ canvas.requestPointerLock()?.catch(()=>{});return; }
        if(e.button!==0||document.pointerLockElement===canvas) return;
        pointer=e.pointerId;
        isFinger=e.pointerType==="touch";
        canvas.setPointerCapture(pointer);
        point(e,1);
    });
    canvas.addEventListener("pointermove",e=>{
        if(active&&e.isPrimary&&document.pointerLockElement!==canvas) point(e);
    });
    canvas.addEventListener("pointerup",e=>{
        if(!active||pointer!==e.pointerId) return;
        pointer=null;
        point(e,0);
    });
    canvas.addEventListener("pointercancel",e=>{if(active&&pointer===e.pointerId) cancelPointer();});
    canvas.addEventListener("lostpointercapture",e=>{if(active&&pointer===e.pointerId) cancelPointer();});
    canvas.addEventListener("mousemove",e=>{if(active && document.pointerLockElement===canvas) api.Look(e.movementX,e.movementY);});
    device.lost.then(info=>stop(info.message||"WebGPU デバイスとの接続が切れました。"));
    window.addEventListener("pagehide",()=>stop(),{once:true});requestAnimationFrame(draw);
}
start().catch(error=>{status.textContent=error.message;console.error(error);});
