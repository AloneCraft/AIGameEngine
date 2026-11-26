const max32=0xffffffff;
const max16=0xffff;
const utf8=new TextEncoder();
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
