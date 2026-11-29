const max32=0xffffffff;
const max16=0xffff;
const utf8=new TextEncoder();
const decodeName=new TextDecoder("utf-8",{fatal:true});
const crcTable=Uint32Array.from({length:256},(_,value)=>{
    for(let bit=0;bit<8;bit++)value=(value>>>1)^((value&1)?0xedb88320:0);
    return value;
});

function header(size,signature){
    const bytes=new Uint8Array(size);
    const data=new DataView(bytes.buffer);
    data.setUint32(0,signature,true);
    return {bytes,short:(offset,value)=>data.setUint16(offset,value,true),long:(offset,value)=>data.setUint32(offset,value,true)};
}

function localHeader(nameLength){
    const {bytes,short}=header(30,0x04034b50);
    short(4,20);
    short(6,0x0808);
    short(12,33);
    short(26,nameLength);
    return bytes;
}

function centralHeader(nameLength,checksum,size,offset){
    const {bytes,short,long}=header(46,0x02014b50);
    short(4,20);
    short(6,20);
    short(8,0x0808);
    short(14,33);
    long(16,checksum);
    long(20,size);
    long(24,size);
    short(28,nameLength);
    long(42,offset);
    return bytes;
}

export async function writeZip(entries,destination,progress){
    const writer=destination.getWriter();
    let offset=0;
    const central=[];
    async function write(bytes){
        if(offset+bytes.length>=max32)throw new Error("ZIP は 4 GiB 未満にしてください。");
        await writer.write(bytes);
        offset+=bytes.length;
    }
    try{
        if(entries.length>=max16)throw new Error("ZIP に含められるファイル数の上限を超えています。");
        let length=22;
        const names=entries.map(({path,file})=>{
            const name=utf8.encode(path);
            if(name.length>max16)throw new Error("ZIP 内のファイル名が長すぎます。");
            length+=92+2*name.length+file.size;
            return name;
        });
        if(length>=max32)throw new Error("ZIP は 4 GiB 未満にしてください。");
        for(let index=0;index<entries.length;index++){
            const {file}=entries[index];
            const name=names[index];
            const start=offset;
            await write(localHeader(name.length));
            await write(name);
            let checksum=max32;
            let size=0;
            for await(const chunk of file.stream()){
                for(const byte of chunk)checksum=crcTable[(checksum^byte)&255]^(checksum>>>8);
                await write(chunk);
                size+=chunk.length;
                progress(offset,length);
            }
            if(size!==file.size)throw new Error("書き出し中にファイルのサイズが変わりました。");
            checksum=(checksum^max32)>>>0;
            const descriptor=header(16,0x08074b50);
            descriptor.long(4,checksum);
            descriptor.long(8,size);
            descriptor.long(12,size);
            await write(descriptor.bytes);
            central.push({entry:centralHeader(name.length,checksum,size,start),name});
        }
        const centralStart=offset;
        for(const {entry,name} of central){
            await write(entry);
            await write(name);
        }
        const end=header(22,0x06054b50);
        end.short(8,central.length);
        end.short(10,central.length);
        end.long(12,offset-centralStart);
        end.long(16,centralStart);
        await write(end.bytes);
        await writer.close();
        progress(length,length);
    }catch(error){
        await writer.abort(error).catch(()=>{});
        throw error;
    }finally{writer.releaseLock();}
}

async function view(blob,start,end){
    return new DataView(await blob.slice(start,end).arrayBuffer());
}

export async function readZipEntries(zip){
    const invalid=()=>new Error("ZIP の構造が不正か、この形式の ZIP には対応していません。");
    if(zip.size<22||zip.size>=max32)throw invalid();
    const tailStart=Math.max(0,zip.size-22-max16);
    const tail=await view(zip,tailStart,zip.size);
    let end=tail.byteLength-22;
    for(;end>=0;end--){
        if(tail.getUint32(end,true)===0x06054b50&&end+22+tail.getUint16(end+20,true)===tail.byteLength)break;
    }
    if(end<0)throw invalid();
    const count=tail.getUint16(end+10,true);
    const centralSize=tail.getUint32(end+12,true);
    const start=tail.getUint32(end+16,true);
    if(!count||count===max16||tail.getUint32(end+4,true)!==0||tail.getUint16(end+8,true)!==count
        ||centralSize>48*1024*1024||start+centralSize!==tailStart+end)throw invalid();
    const central=await view(zip,start,start+centralSize);
    const entries=[];
    let offset=0,total=0;
    for(let index=0;index<count;index++){
        if(offset+46>centralSize||central.getUint32(offset,true)!==0x02014b50)throw invalid();
        const flags=central.getUint16(offset+8,true),method=central.getUint16(offset+10,true);
        const crc=central.getUint32(offset+16,true),compressed=central.getUint32(offset+20,true);
        const size=central.getUint32(offset+24,true),nameLength=central.getUint16(offset+28,true);
        const next=offset+46+nameLength+central.getUint16(offset+30,true)+central.getUint16(offset+32,true);
        const local=central.getUint32(offset+42,true);
        if(next>centralSize||!nameLength||nameLength>2048||central.getUint16(offset+34,true)!==0
            ||(flags&~0x080e)!==0||(method!==0&&method!==8)||(method===0&&compressed!==size)
            ||(central.getUint32(offset+38,true)>>>16&0xf000)===0xa000||local+30+compressed>start)throw invalid();
        const name=decodeName.decode(new Uint8Array(central.buffer,offset+46,nameLength));
        if(size>max32-1-total||(size>1024*1024&&size/1000>compressed)){
            throw new Error("ZIP は展開サイズまたは圧縮率の上限を超えています。");
        }
        total+=size;
        entries.push({name,size,stream:async()=>{
            const record=await view(zip,local,local+30);
            const dataStart=local+30+nameLength+record.getUint16(28,true);
            if(record.getUint32(0,true)!==0x04034b50||record.getUint16(6,true)!==flags
                ||record.getUint16(8,true)!==method||record.getUint16(26,true)!==nameLength||dataStart+compressed>start
                ||decodeName.decode(await zip.slice(local+30,local+30+nameLength).arrayBuffer())!==name)throw invalid();
            let input=zip.slice(dataStart,dataStart+compressed).stream();
            if(method===8)input=input.pipeThrough(new DecompressionStream("deflate-raw"));
            let written=0,checksum=max32;
            return input.pipeThrough(new TransformStream({
                transform(chunk,controller){
                    written+=chunk.length;
                    if(written>size)throw invalid();
                    for(const byte of chunk)checksum=crcTable[(checksum^byte)&255]^(checksum>>>8);
                    controller.enqueue(chunk);
                },
                flush(){if(written!==size||((checksum^max32)>>>0)!==crc)throw invalid();}
            }));
        }});
        offset=next;
    }
    if(offset!==centralSize)throw invalid();
    return entries;
}
