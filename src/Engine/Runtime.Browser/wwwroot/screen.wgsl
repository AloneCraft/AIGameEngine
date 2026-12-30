// 画面の UI。できあがった絵の上に、画面の点の座標で重ねる。
// 描き方の番号と式は、Windows の ScreenPSMain（StagePresentationShaderSource.cs）と Android の AndroidScreenUi.cs にそろえる。
struct Batch {
    size:vec2f,
    shading:f32,
    scale:f32,
    origin:vec2f,
    unused:vec2f,
}
struct Corner {
    @builtin(position) position:vec4f,
    @location(0) uv:vec2f,
    @location(1) color:vec4f,
}
@group(0) @binding(0) var<uniform> batch:Batch;
@group(0) @binding(1) var smoothly:sampler;
@group(0) @binding(2) var image:texture_2d<f32>;
@group(0) @binding(3) var behind:texture_2d<f32>;

@vertex fn screen_vertex(@location(0) position:vec2f,@location(1) uv:vec2f,@location(2) color:vec4f)->Corner {
    return Corner(vec4f(position.x*2/batch.size.x-1,1-position.y*2/batch.size.y,0,1),uv,color);
}

@fragment fn screen_fragment(in:Corner)->@location(0) vec4f {
    // 傾きを使う計算は、分かれ道の前で全部済ませる。
    let texel=textureSample(image,smoothly,in.uv);
    let change=fwidth(texel);
    let across=dpdx(in.uv);
    let down=dpdy(in.uv);
    if(batch.shading>8.5){
        let middle=batch.origin+(floor((in.position.xy-batch.origin)/batch.scale)+.5)*batch.scale;
        let toMiddle=middle-in.position.xy;
        let place=in.uv+across*toMiddle.x+down*toMiddle.y;
        let kind=floor(in.color.r);
        let tint=vec4f((in.color.r-kind)*2-.5,in.color.gba);
        let size=vec2i(textureDimensions(image));
        if(kind<.5){
            return textureLoad(image,clamp(vec2i(floor(place*vec2f(size))),vec2i(0),size-1),0)*tint;
        }
        let mark=u32(kind+.5)-1;
        let fine=vec2f(size)*1024;
        let nextAcross=round(across*batch.scale*fine)/fine;
        let nextDown=round(down*batch.scale*fine)/fine;
        let exact=(floor((in.uv+(nextAcross*toMiddle.x+nextDown*toMiddle.y)/batch.scale)*fine)+.5)/fine;
        let here=textureSampleLevel(image,smoothly,exact,0)[mark&3];
        let right=textureSampleLevel(image,smoothly,exact+nextAcross,0)[mark&3];
        let under=textureSampleLevel(image,smoothly,exact+nextDown,0)[mark&3];
        let perDot=max(abs(right-here),abs(under-here));
        return vec4f(tint.rgb,tint.a*step(f32(mark>>2)/256-.25*min(perDot,.3),here));
    }
    if(batch.shading>7.5){
        let shown=textureLoad(behind,vec2i(in.position.xy),0).rgb;
        let grey=dot(shown,vec3f(.2126,.7152,.0722));
        return vec4f(saturate(mix(vec3f(grey),shown,batch.scale)*in.color.rgb),in.color.a);
    }
    if(batch.shading>6.5){
        let way=floor(in.color.r);
        let color=vec4f((in.color.r-way)*2-.5,in.color.gba);
        if(way<.5){return texel*color;}
        let code=u32(way+.5)-1;
        let inside=texel[code&3];
        let edge=f32(code>>2)/256;
        let width=max(change[code&3],1./255);
        return vec4f(color.rgb,color.a*smoothstep(edge-width,edge+width,inside));
    }
    if(batch.shading>2.5){
        let center=batch.origin+(floor((in.position.xy-batch.origin)/batch.scale)+.5)*batch.scale;
        let delta=center-in.position.xy;
        let uv=in.uv+across*delta.x+down*delta.y;
        let here=textureSampleLevel(image,smoothly,uv,0).a;
        let right=textureSampleLevel(image,smoothly,uv+across*batch.scale,0).a;
        let under=textureSampleLevel(image,smoothly,uv+down*batch.scale,0).a;
        let step_=max(abs(right-here),abs(under-here));
        return vec4f(in.color.rgb,in.color.a*step(.5-.25*min(step_,.3),here));
    }
    if(batch.shading>1.5){
        let size=vec2i(textureDimensions(image));
        return textureLoad(image,clamp(vec2i(in.uv*vec2f(size)),vec2i(0),size-1),0)*in.color;
    }
    if(batch.shading>.5){
        let width=max(change.a,1./255);
        return vec4f(in.color.rgb,in.color.a*smoothstep(.5-width,.5+width,texel.a));
    }
    return texel*in.color;
}

// 取っておいた絵を、そのまま敷く。
@group(0) @binding(0) var kept:texture_2d<f32>;
@vertex fn kept_vertex(@builtin(vertex_index) index:u32)->@builtin(position) vec4f {
    return vec4f(f32((index<<1)&2)*2-1,f32(index&2)*2-1,0,1);
}
@fragment fn kept_fragment(@builtin(position) position:vec4f)->@location(0) vec4f {
    return textureLoad(kept,vec2i(position.xy),0);
}
