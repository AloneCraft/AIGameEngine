// 画面の UI を WebGPU で描く。三角形、書き足す絵、3D を止めるかどうかは C# の BrowserScreen が決め、1 つの列にする。ここは、それを読んで描くだけ。
const headerWords=8,batchWords=8,uploadWords=8,vertexBytes=32,batchBytes=32;
const keep=1,show=2,behindShading=8;

export async function createScreen(device,api,format) {
    const module=device.createShaderModule({label:"aige-screen",code:await (await fetch("./screen.wgsl")).text()});
    const layout=device.createBindGroupLayout({entries:[
        {binding:0,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{hasDynamicOffset:true,minBindingSize:batchBytes}},
        {binding:1,visibility:GPUShaderStage.FRAGMENT,sampler:{}},
        {binding:2,visibility:GPUShaderStage.FRAGMENT,texture:{}},
        {binding:3,visibility:GPUShaderStage.FRAGMENT,texture:{}},
    ]});
    const pipeline=await device.createRenderPipelineAsync({label:"aige-screen",layout:device.createPipelineLayout({bindGroupLayouts:[layout]}),
        vertex:{module,entryPoint:"screen_vertex",buffers:[{arrayStride:vertexBytes,attributes:[
            {shaderLocation:0,format:"float32x2",offset:0},{shaderLocation:1,format:"float32x2",offset:8},{shaderLocation:2,format:"float32x4",offset:16}]}]},
        fragment:{module,entryPoint:"screen_fragment",targets:[{format,blend:{
            color:{srcFactor:"src-alpha",dstFactor:"one-minus-src-alpha"},alpha:{srcFactor:"zero",dstFactor:"one"}}}]},
        primitive:{topology:"triangle-list"}});
    const keptPipeline=await device.createRenderPipelineAsync({label:"aige-screen-kept",layout:"auto",
        vertex:{module,entryPoint:"kept_vertex"},fragment:{module,entryPoint:"kept_fragment",targets:[{format}]},primitive:{topology:"triangle-list"}});
    const sampler=device.createSampler({magFilter:"linear",minFilter:"linear"});
    const stride=Math.max(batchBytes,device.limits.minUniformBufferOffsetAlignment);
    const blank=picture(1,1,"rgba8unorm",GPUTextureUsage.TEXTURE_BINDING);
    const images=new Map();
    let vertices,batches,behind,kept,keptGroup,frame;

    function picture(width,height,format,usage) {
        return device.createTexture({label:"aige-screen-image",size:[width,height],format,usage});
    }
    function room(buffer,size,usage,label) {
        if(buffer?.size>=size) return buffer;
        buffer?.destroy();
        return device.createBuffer({label,size:size*2,usage:usage|GPUBufferUsage.COPY_DST});
    }
    /** 画面と同じ大きさの、写し先。大きさが同じなら使い回す。 */
    function copyTarget(old,width,height) {
        if(old?.width===width&&old.height===height) return old;
        old?.destroy();
        return picture(width,height,format,GPUTextureUsage.COPY_DST|GPUTextureUsage.TEXTURE_BINDING);
    }
    /** このフレームの UI を読む。3D の絵を、敷くだけでよい（描かなくてよい）なら isShown が true。 */
    function read() {
        const bytes=api.Screen();
        const words=new Uint32Array(bytes.buffer,bytes.byteOffset,bytes.byteLength>>2);
        const [width,height,hold,batchCount,vertexCount,uploadCount]=words;
        let at=headerWords;
        const list=[];
        const values=new Float32Array(words.buffer,words.byteOffset,words.length);
        for(let i=0;i<batchCount;i++,at+=batchWords){
            list.push({image:words[at],shading:words[at+1],first:words[at+2],count:words[at+3],scale:values[at+4],originX:values[at+5],originY:values[at+6]});
        }
        const points=bytes.subarray(at*4,at*4+vertexCount*vertexBytes);
        at+=vertexCount*vertexBytes/4;
        for(let i=0;i<uploadCount;i++){
            const [id,fullWidth,fullHeight,x,y,partWidth,partHeight]=words.subarray(at,at+uploadWords);
            at+=uploadWords;
            if(!images.has(id)) images.set(id,{texture:picture(fullWidth,fullHeight,"rgba8unorm",GPUTextureUsage.COPY_DST|GPUTextureUsage.TEXTURE_BINDING)});
            const size=partWidth*partHeight*4;
            device.queue.writeTexture({texture:images.get(id).texture,origin:[x,y]},bytes.subarray(at*4,at*4+size),{bytesPerRow:partWidth*4},[partWidth,partHeight]);
            at+=size/4;
        }
        // 描き先を読み返す時だけ、写せる描き先にしてもらう。
        const readsTarget=hold===keep||list.some(item=>item.shading===behindShading);
        frame={width,height,list,points,isKept:hold===keep,isShown:hold===show,readsTarget};
        return frame;
    }
    function groupOf(item) {
        const image=images.get(item.image);
        if(item.shading!==behindShading&&!image) return;
        const back=item.shading===behindShading?behind:blank;
        if(item.shading===behindShading||!image.group){
            const group=device.createBindGroup({layout,entries:[{binding:0,resource:{buffer:batches,size:batchBytes}},{binding:1,resource:sampler},
                {binding:2,resource:(image?.texture??blank).createView()},{binding:3,resource:back.createView()}]});
            if(item.shading===behindShading) return group;
            image.group=group;
        }
        return image.group;
    }
    /** 3D の絵ができた target へ重ねる。 */
    function draw(encoder,target) {
        const pass=()=>encoder.beginRenderPass({label:"aige-screen",colorAttachments:[{view:target.createView(),loadOp:"load",storeOp:"store"}]});
        if(frame.isKept){
            const next=copyTarget(kept,target.width,target.height);
            if(next!==kept){
                kept=next;
                keptGroup=device.createBindGroup({layout:keptPipeline.getBindGroupLayout(0),entries:[{binding:0,resource:kept.createView()}]});
            }
            encoder.copyTextureToTexture({texture:target},{texture:kept},[target.width,target.height]);
        }
        if(frame.isShown){
            const lay=pass();
            lay.setPipeline(keptPipeline);lay.setBindGroup(0,keptGroup);lay.draw(3);lay.end();
        }
        if(!frame.list.length) return;
        vertices=room(vertices,frame.points.byteLength,GPUBufferUsage.VERTEX,"aige-screen-vertices");
        device.queue.writeBuffer(vertices,0,frame.points);
        const before=batches;
        batches=room(batches,frame.list.length*stride,GPUBufferUsage.UNIFORM,"aige-screen-batches");
        if(before!==batches) for(const image of images.values()) image.group=undefined;
        const data=new Float32Array(frame.list.length*stride/4);
        frame.list.forEach((item,index)=>data.set([frame.width,frame.height,item.shading,item.scale,item.originX,item.originY],index*stride/4));
        device.queue.writeBuffer(batches,0,data);
        let open;
        const begin=()=>{
            open=pass();
            open.setPipeline(pipeline);
            open.setVertexBuffer(0,vertices);
        };
        frame.list.forEach((item,index)=>{
            if(item.shading===behindShading){
                // 奥に描いた物を読むので、いったん描き終えて写す。
                open?.end();
                open=undefined;
                behind=copyTarget(behind,target.width,target.height);
                encoder.copyTextureToTexture({texture:target},{texture:behind},[target.width,target.height]);
            }
            // C# が渡さない絵（描き先として使う絵など）は、飛ばす。
            const group=groupOf(item);
            if(!group) return;
            if(!open) begin();
            open.setBindGroup(0,group,[index*stride]);
            open.draw(item.count,1,item.first);
        });
        open?.end();
    }
    function destroy() {
        for(const image of images.values()) image.texture.destroy();
        for(const item of [vertices,batches,behind,kept,blank]) item?.destroy();
        images.clear();
    }
    return {read,draw,destroy};
}
