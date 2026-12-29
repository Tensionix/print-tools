// Run with Node.js, sharp and pngjs. Prebuilt icons ship with the project.
const fs = require("node:fs");
const assert = require("node:assert/strict");
const sharp = require("sharp");
const {PNG} = require("pngjs");
process.chdir(__dirname);
const sizes = [16,20,24,32,40,48,64,96,128,256];

function dib(rgba, n) {
    const stride = Math.ceil(n/32)*4;
    const out = Buffer.alloc(40+n*n*4+stride*n);
    out.writeUInt32LE(40,0);
    out.writeUInt32LE(n,4);
    out.writeUInt32LE(2*n,8);
    out.writeUInt16LE(1,12);
    out.writeUInt16LE(32,14);
    out.writeUInt32LE(n*n*4,20);
    for (let y=0; y<n; y++) for(let x=0; x<n; x++){
        const src = 4*((n-1-y)*n+x), dst = 40+4*(y*n+x);
        out[dst] = rgba[src+2]; out[dst+1] = rgba[src+1];
        out[dst+2] = rgba[src]; out[dst+3] = rgba[src+3];
        if (!rgba[src+3]) out[40+n*n*4+y*stride+(x>>3)] |= 128>>(x%8);
    }
    return out;
}
async function exportIcon(){
    const master = await sharp("app.svg").ensureAlpha().png().toBuffer();
    fs.writeFileSync("app.png",master);
    const raw = PNG.sync.read(master);
    assert.equal(raw.width,1024); assert.equal(raw.height,1024);
    const header=Buffer.alloc(6+sizes.length*16);
    header.writeUInt16LE(1,2); header.writeUInt16LE(sizes.length,4);
    let offset=header.length, frames=[], previews=[];
    for(const [i,n] of sizes.entries()){
        const png=await sharp(master).resize(n,n).png().toBuffer();
        const image=PNG.sync.read(png);
        const entry = n===256 ? png : dib(image.data,n);
        let p=6+i*16;
        header[p]=header[p+1]=n%256;
        header.writeUInt16LE(1,p+4); header.writeUInt16LE(32,p+6);
        header.writeUInt32LE(entry.length,p+8); header.writeUInt32LE(offset,p+12);
        frames.push(entry); offset+=entry.length;
        previews.push(png);
    }
    const icon=Buffer.concat([header,...frames]);
    fs.writeFileSync("app.ico",icon);
    let x=10;
    const strip=previews.map((input,i)=>{let left=x; x+=sizes[i]+12; return {input,left,top:Math.floor((280-sizes[i])/2)}});
    await sharp({create:{width:x,height:280,channels:4,background:"#d7dfe9"}}).composite(strip).png().toFile("preview.png");
    const check = fs.readFileSync("app.ico");
    const verified=[];
    for(const [i,n] of sizes.entries()){
        const p=6+i*16, start=check.readUInt32LE(p+12), bytes=check.readUInt32LE(p+8);
        assert.equal(check[p]||256,n); assert.equal(check[p+1]||256,n);
        const data=check.subarray(start,start+bytes);
        let buf;
        if(n===256) buf=PNG.sync.read(data).data;
        else{
            assert.equal(data.readUInt32LE(4),n); assert.equal(data.readUInt32LE(8),2*n);
            buf=Buffer.alloc(n*n*4);
            for(let j=0;j<n*n;j++){
                const s=40+4*((n-1-Math.floor(j/n))*n+j%n);
                buf.set([data[s+2],data[s+1],data[s],data[s+3]],4*j);
            }
        }
        assert.deepEqual(buf,PNG.sync.read(previews[i]).data);
        assert.equal(buf[(n*n/2+n/2)*4+3],255);
        for (const c of [0,n-1,n*n-n,n*n-1]) assert.ok(buf[c*4+3] < 20);
        verified.push(n);
    }
    fs.writeFileSync("validation.json",JSON.stringify({master:raw.width,decodedMatches:verified,alpha:"verified"},null,2)+"\n");
}
exportIcon().catch(e=>{ console.error(e.message.slice(0,200)); process.exitCode=1; });
