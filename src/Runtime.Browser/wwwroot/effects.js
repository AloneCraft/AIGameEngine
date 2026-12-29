// C# で書いた効果を WebGPU で動かす。計算の順番は C# の EffectSchedule が決め、BrowserEffects が数の列にする。ここは、その列を読んで命令を出すだけ。
const headerWords=40,planWords=36,spriteBytes=48,pointBytes=24;
const open=1,given=2,drawn=3,run=4,runIndirect=5,show=6,close=7,shape=8,fog=9,keep=10,giveBack=11;
const ribbonLook=2,meshLook=3,liquidLook=5;
const viewBytes=160;

export async function createEffects(device,api) {
    const code=await (await fetch("./effects.wgsl")).text();
    const module=device.createShaderModule({label:"aige-effect-sprites",code});
    const storages=new Map(),boxPipelines=new Map(),shapes=new Map(),kernels=[],uploads=new Map();
    const alignment=Math.max(device.limits.minUniformBufferOffsetAlignment,device.limits.minStorageBufferOffsetAlignment);
    const viewBuffer=device.createBuffer({label:"aige-effect-view",size:viewBytes,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const viewData=new Float32Array(viewBytes/4);
    let looks,meshPipeline,combinePipeline,gathered,combined,groups,sceneViews;

    // 粒 1 つ分の値。first は、シェーダーでの最初の番号。
    const particleAt=first=>({arrayStride:spriteBytes,stepMode:"instance",attributes:[0,1,2].map(index=>({shaderLocation:first+index,format:"float32x4",offset:index*16}))});
    function sprites(vertex,entryPoint,buffers) {
        return device.createRenderPipeline({label:`aige-effect-${vertex}-${entryPoint}`,layout:"auto",vertex:{module,entryPoint:vertex,buffers},
            fragment:{module,entryPoint,targets:[{format:"rgba16float",blend:{
                color:{srcFactor:"one",dstFactor:"one-minus-src-alpha"},alpha:{srcFactor:"zero",dstFactor:"one-minus-src-alpha"}}}]},
            primitive:{topology:"triangle-list"}});
    }
    function kernelOf(number) {
        return kernels[number]??=(()=>{
            const code=api.EffectText(number);
            const pipeline=device.createComputePipeline({label:"aige-effect-"+number,layout:"auto",
                compute:{module:device.createShaderModule({label:"aige-effect-"+number,code}),entryPoint:"main"}});
            // 置き場は番号で選ぶ。使う物だけが宣言してある。
            const slots=[...code.matchAll(/@binding\((\d+)\)/g)].map(match=>+match[1]);
            return {pipeline,slots,layout:pipeline.getBindGroupLayout(0)};
        })();
    }
    function storage(words,label,extra=0) {
        return device.createBuffer({label,size:words*4,usage:GPUBufferUsage.STORAGE|extra});
    }
    // 1 フレームに CPU から渡す値を、1 つの置き場にまとめる。
    function pack(label,parts,usage) {
        let size=0;
        const offsets=parts.map(part=>{const at=size;size+=Math.ceil(part.byteLength/alignment)*alignment;return at;});
        let buffer=uploads.get(label);
        if(!buffer||buffer.size<size) {
            buffer?.destroy();
            buffer=device.createBuffer({label,size:Math.max(size,alignment)*2,usage:usage|GPUBufferUsage.COPY_DST});
            uploads.set(label,buffer);
        }
        const data=new Uint8Array(size);
        parts.forEach((part,index)=>data.set(new Uint8Array(part.buffer,part.byteOffset,part.byteLength),offsets[index]));
        device.queue.writeBuffer(buffer,0,data);
        return {buffer,offsets};
    }
    function release(id) {
        const old=storages.get(id);
        storages.delete(id);
        for(const buffer of [old.data,old.cells,old.args,...old.drawn,...old.kept.values()]) buffer.destroy();
    }
    /** 粒を進め、描く物を書く。描く物の一覧を返す。 */
    function advance(encoder,lensX,lensY) {
        const bytes=api.Effects(lensX,lensY);
        if(bytes.byteLength===0) return [];
        const words=new Uint32Array(bytes.buffer,bytes.byteOffset,bytes.byteLength/4);
        viewData.set(new Float32Array(words.buffer,words.byteOffset,32));
        const plans=[],values=[],calls=[],shown=[];
        let current,given_=0,target=0;
        for(let at=headerWords;at<words.length;) {
            switch(words[at++]) {
                case open: {
                    const [id,isNew,isGrown,dataWords,cellWords,drawnWords,argWords,drawings]=words.subarray(at,at+8);
                    at+=8;
                    if(isNew) storages.set(id,{data:storage(dataWords,"aige-effect-data",GPUBufferUsage.COPY_SRC|GPUBufferUsage.COPY_DST),drawn:[],kept:new Map()});
                    current=storages.get(id);
                    if(isGrown) {
                        for(const buffer of [current.cells,current.args,...current.drawn]) buffer?.destroy();
                        current.cells=storage(cellWords,"aige-effect-cells");
                        current.args=storage(argWords,"aige-effect-args",GPUBufferUsage.INDIRECT);
                        current.drawn=Array.from({length:drawings},()=>storage(drawnWords,"aige-effect-drawn",GPUBufferUsage.VERTEX));
                    }
                    target=0;
                    break;
                }
                case given: {
                    const count=words[at++];
                    given_=values.push(words.subarray(at,at+count))-1;
                    at+=count;
                    break;
                }
                case drawn: target=words[at++]; break;
                case run: case runIndirect: {
                    const isIndirect=words[at-1]===runIndirect;
                    plans.push(words.subarray(at+2,at+2+planWords));
                    calls.push({kernel:kernelOf(words[at]),count:words[at+1],isIndirect,storage:current,target,value:given_});
                    at+=2+planWords;
                    break;
                }
                case keep: case giveBack: calls.push({slot:words[at],isKeep:words[at-1]===keep,storage:current}); at++; break;
                case show: shown.push({storage:storages.get(words[at]),drawing:words[at+1],look:words[at+2],argsWord:words[at+3],shape:shapes.get(words[at+4])}); at+=5; break;
                case fog: {
                    const [look,id,drawing,first,r,u,f]=words.subarray(at,at+7);
                    const reals=new Float32Array(words.buffer,words.byteOffset+(at+7)*4,10);
                    at+=17;
                    // シェーダーの FogBox と同じ並び。
                    const box=new ArrayBuffer(64);
                    new Float32Array(box).set(reals.subarray(0,7));
                    new Float32Array(box).set(reals.subarray(7),8);
                    new Uint32Array(box).set([r,u,f,first/2],12);
                    shown.push({storage:storages.get(id),drawing,look,box:new Uint8Array(box)});
                    break;
                }
                case shape: {
                    const [id,count]=words.subarray(at,at+2);
                    at+=2;
                    const buffer=device.createBuffer({label:"aige-effect-shape",size:count*4,usage:GPUBufferUsage.VERTEX|GPUBufferUsage.COPY_DST});
                    device.queue.writeBuffer(buffer,0,words,at,count);
                    shapes.set(id,buffer);
                    at+=count;
                    break;
                }
                case close: release(words[at++]); break;
                default: throw new Error("効果の命令が読めません。");
            }
        }
        if(calls.length) {
            const planUpload=pack("aige-effect-plans",plans,GPUBufferUsage.UNIFORM);
            const valueUpload=pack("aige-effect-values",values,GPUBufferUsage.STORAGE);
            let pass,index=-1;
            for(const call of calls) {
                if(call.slot!==undefined) {
                    // 置き場の写しは、計算のまとまりの外でしか作れない。
                    pass?.end();
                    pass=undefined;
                    const {data,kept}=call.storage;
                    if(!kept.has(call.slot)) kept.set(call.slot,device.createBuffer({label:"aige-effect-kept",size:data.size,usage:GPUBufferUsage.COPY_SRC|GPUBufferUsage.COPY_DST}));
                    const copy=kept.get(call.slot);
                    if(call.isKeep) encoder.copyBufferToBuffer(data,0,copy,0,data.size);
                    else encoder.copyBufferToBuffer(copy,0,data,0,data.size);
                    continue;
                }
                index++;
                pass??=encoder.beginComputePass({label:"aige-effects"});
                const {data,cells,args,drawn}=call.storage;
                const resources=[
                    {buffer:planUpload.buffer,offset:planUpload.offsets[index],size:planWords*4},{buffer:data},{buffer:cells},{buffer:drawn[call.target]},
                    {buffer:valueUpload.buffer,offset:valueUpload.offsets[call.value],size:values[call.value].byteLength},{buffer:args},
                ];
                pass.setPipeline(call.kernel.pipeline);
                pass.setBindGroup(0,device.createBindGroup({layout:call.kernel.layout,
                    entries:call.kernel.slots.map(binding=>({binding,resource:resources[binding]}))}));
                if(call.isIndirect) pass.dispatchWorkgroupsIndirect(args,call.count*4);
                else pass.dispatchWorkgroups(call.count);
            }
            pass?.end();
        }
        return shown;
    }
    /** 不透明な形を、場面の色と深度に足す。 */
    function drawMeshes(encoder,meshes,color,depth) {
        meshPipeline??=device.createRenderPipeline({label:"aige-effect-mesh",layout:"auto",
            vertex:{module,entryPoint:"mesh",buffers:[particleAt(0),{arrayStride:pointBytes,attributes:[3,4].map((shaderLocation,index)=>({shaderLocation,format:"float32x3",offset:index*12}))}]},
            fragment:{module,entryPoint:"solid",targets:[{format:"rgba16float"}]},primitive:{topology:"triangle-list"},
            depthStencil:{format:depth.format,depthCompare:"less",depthWriteEnabled:true}});
        const pass=encoder.beginRenderPass({label:"aige-effect-meshes",colorAttachments:[{view:color.createView(),loadOp:"load",storeOp:"store"}],
            depthStencilAttachment:{view:depth.createView(),depthLoadOp:"load",depthStoreOp:"store"}});
        pass.setPipeline(meshPipeline);
        pass.setBindGroup(0,device.createBindGroup({layout:meshPipeline.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:viewBuffer}}]}));
        for(const {storage,drawing,argsWord,shape} of meshes) {
            pass.setVertexBuffer(0,storage.drawn[drawing]);
            pass.setVertexBuffer(1,shape);
            pass.drawIndirect(storage.args,argsWord*4);
        }
        pass.end();
    }
    /** 粒を集めて、場面の色と合わせた画像を返す。 */
    function draw(encoder,shown,color,depth) {
        device.queue.writeBuffer(viewBuffer,0,viewData);
        const meshes=shown.filter(({look})=>look===meshLook),gatheredOnes=shown.filter(({look})=>look!==meshLook);
        if(meshes.length) drawMeshes(encoder,meshes,color,depth);
        if(!gatheredOnes.length) return color;
        // 描き方の番号の順。帯は、同じ置き場を 1 点ずらして 2 度つなぎ、次の点も読む。
        looks??=[sprites("particle","glow",[particleAt(0)]),sprites("particle","smoke",[particleAt(0)]),sprites("ribbon","glow",[particleAt(0),particleAt(3)])];
        combinePipeline??=device.createRenderPipeline({label:"aige-effect-combine",layout:"auto",vertex:{module,entryPoint:"cover"},
            fragment:{module,entryPoint:"combine",targets:[{format:"rgba16float"}]},primitive:{topology:"triangle-list"}});
        if(sceneViews?.color!==color) {
            gathered?.destroy();combined?.destroy();
            const target=label=>device.createTexture({label,size:[color.width,color.height],format:"rgba16float",
                usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
            gathered=target("aige-effect-gathered");combined=target("aige-effect-combined");
            sceneViews={color,gathered:gathered.createView(),combined:combined.createView()};
            const view={binding:0,resource:{buffer:viewBuffer}};
            groups=looks.map(pipeline=>device.createBindGroup({layout:pipeline.getBindGroupLayout(0),entries:[view,{binding:1,resource:depth.createView()}]}));
            groups.push(device.createBindGroup({layout:combinePipeline.getBindGroupLayout(0),
                entries:[{binding:2,resource:color.createView()},{binding:3,resource:sceneViews.gathered}]}));
        }
        const boxes=gatheredOnes.filter(({box})=>box);
        if(boxes.length) {
            for(const {look} of boxes) if(!boxPipelines.has(look)) boxPipelines.set(look,device.createRenderPipeline({label:"aige-effect-box",layout:"auto",vertex:{module,entryPoint:"fogBox"},
                fragment:{module,entryPoint:look===liquidLook?"liquid":"fog",targets:[{format:"rgba16float",blend:{
                    color:{srcFactor:"one",dstFactor:"one-minus-src-alpha"},alpha:{srcFactor:"zero",dstFactor:"one-minus-src-alpha"}}}]},primitive:{topology:"triangle-list"}}));
            const {buffer,offsets}=pack("aige-effect-fogs",boxes.map(({box})=>box),GPUBufferUsage.UNIFORM);
            boxes.forEach((item,index)=>{item.group=device.createBindGroup({layout:boxPipelines.get(item.look).getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:viewBuffer}},
                {binding:1,resource:depth.createView()},{binding:4,resource:{buffer,offset:offsets[index],size:64}},{binding:5,resource:{buffer:item.storage.drawn[item.drawing]}}]});});
        }
        const pass=encoder.beginRenderPass({label:"aige-effect-gather",colorAttachments:[{view:sceneViews.gathered,loadOp:"clear",storeOp:"store",clearValue:[0,0,0,1]}]});
        for(const {storage,drawing,look,argsWord,group} of gatheredOnes) {
            if(group) {
                pass.setPipeline(boxPipelines.get(look));
                pass.setBindGroup(0,group);
                pass.draw(36);
                continue;
            }
            pass.setPipeline(looks[look]);
            pass.setBindGroup(0,groups[look]);
            pass.setVertexBuffer(0,storage.drawn[drawing]);
            if(look===ribbonLook) pass.setVertexBuffer(1,storage.drawn[drawing],spriteBytes);
            pass.drawIndirect(storage.args,argsWord*4);
        }
        pass.end();
        const merge=encoder.beginRenderPass({label:"aige-effect-combine",colorAttachments:[{view:sceneViews.combined,loadOp:"clear",storeOp:"store",clearValue:[0,0,0,0]}]});
        merge.setPipeline(combinePipeline);
        merge.setBindGroup(0,groups.at(-1));
        merge.draw(3);
        merge.end();
        return combined;
    }
    function destroy() {
        for(const id of [...storages.keys()]) release(id);
        for(const buffer of [...uploads.values(),...shapes.values()]) buffer.destroy();
        viewBuffer.destroy();gathered?.destroy();combined?.destroy();
    }
    return {advance,draw,destroy,get storages(){return storages;}};
}
