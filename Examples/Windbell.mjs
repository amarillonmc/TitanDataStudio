// node TitanDataStudio/Examples/Windbell.mjs <new-folder> [TitanDataStudio.exe] [TitanDataStudio.ini]
// Node 22.2+ and the local Studio build. All terrain, meshes and artwork are generated here.
// The game installation supplies configuration and the NPC/monster registry only.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { crc32, deflateSync } from 'node:zlib';

const [destination, program, config] = process.argv.slice(2);
if (!destination) throw Error('Provide a new output directory. See the first line of this script.');
const root = resolve(destination);
const studioDir=resolve(dirname(fileURLToPath(import.meta.url)),'..');
const bundled=join(studioDir,'TitanDataStudio.exe');
const exe = resolve(program || (existsSync(bundled)?bundled:join(studioDir,'bin/Release/TitanDataStudio.exe')));
const layers = join(root, 'Layers'), art = join(root, 'Art'), project = join(root, 'Windbell.ttworld');
function studio(...args) {
    const result = spawnSync(exe, ['--map', ...(config ? ['--config',resolve(config)] : []), ...args],
        { windowsHide:true, encoding:'utf8' });
    if (result.error) throw result.error;
    if (result.status !== 0) throw Error(args[0] + ' / ' + result.stderr.trim());
    return result.stdout.trim();
}

// RGB PNG without external imaging libraries. Values in scalar planes must be exact grays.
const word = n => {const b=Buffer.alloc(4); b.writeUInt32BE(n); return b;};
function chunk(name, data) {
    const b=Buffer.concat([Buffer.from(name),data]);
    return Buffer.concat([word(data.length), b, word(crc32(b))]);
}
const clamp = (v,lo=0,hi=1) => Math.min(hi,Math.max(lo,v));
function png(path, width, height, pixel) {
    const bytes=Buffer.alloc(height*(1+width*3));
    let p=0;
    for (let y=0;y<height;y++) {
        p++;
        for (let x=0;x<width;x++) {
            const c=pixel(x,y);
            for (const v of Array.isArray(c) ? c : [c,c,c]) bytes[p++]=Math.round(clamp(v,0,255));
        }
    }
    const header=Buffer.concat([word(width),word(height),Buffer.from([8,2,0,0,0])]);
    writeFileSync(path,Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',header),
        chunk('IDAT',deflateSync(bytes)),chunk('IEND',Buffer.alloc(0))]));
}
let seed=314159;
const random=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296);
const {sin,cos,abs,min,max,hypot,floor,round,PI}=Math, tau=2*PI;
const rgb=c=>[c>>16,(c>>8)&255,c&255];

// Small, seamless ground materials. The preview and client repeat a 256px tile every four cells.
const colors=[0x88af57,0x478356,0xf5d290,0xd1995c,0xddd0ac,0x32abc2,0xba7b49,0x768395];
function paintTile(slot) {
    const file=join(art,'Tile'+slot+'.png');
    png(file,256,256,(x,y)=>{
        const u=x*tau/256, v=y*tau/256;
        const w=sin(u*2+sin(5*v))+sin(v*3+cos(u*2))+sin(5*u+6*v);
        let l=(random()-.5)*24+6*w;
        if (slot===5) {
            const wave=sin(v*13+2*sin(3*u)+cos(7*u+v));
            l=l*.4+6*wave+29*Math.pow(max(0,wave),9);
        }
        if (slot===6) {
            const plank=floor(y/16);
            l+= y%16<2 || (x+64*plank)%128<2 ? -64 : 12*sin(2*plank)+5*cos(68*v+w*.5);
        }
        if (slot===4) {
            const row=floor(y/32);
            l+= y%32<2 || (x+32*row)%64<2 ? -56 : 9*sin(2*row+floor((x+32*row)/64));
        }
        return rgb(colors[slot]).map(c=>c+l);
    });
    return file;
}

// A 16-color texture atlas shared by all props. Each triangle uses a single palette entry.
const palette=[0x774039,0xb86a40,0xf2bc69,0xffeed0,0x477596,0x233d57,0xff6742,0xbf3729,
    0xffc43d,0xffffab,0x164941,0x217761,0x69b464,0xafe479,0x687a8b,0xb7cdd0];

// S6 v10 static model, one root bone and one frame. Z points up. One tile spans 100 units.
function mesh(name,build) {
    const triangles=[];
    function triangle(a,b,c,color) {triangles.push({a,b,c,color});}
    function quad(a,b,c,d,k) {triangle(a,b,c,k);triangle(a,c,d,k);}
    function taper(x,y,z,base,top,h,k,sides=8,aspect=1) {
        const point=(i,r,z)=>[x+r*cos((i+.5)*tau/sides),y+r*aspect*sin((i+.5)*tau/sides),z];
        for (let i=0;i<sides;i++) {
            const a=point(i,base,z), b=point(i+1,base,z), c=point(i+1,top,z+h), d=point(i,top,z+h);
            triangle(a,b,c,k);
            if (top) {triangle(a,c,d,k);triangle([x,y,z+h],d,c,k);}
            triangle([x,y,z],b,a,k);
        }
    }
    function box(x,y,z,width,depth,h,k) {
        taper(x,y,z,width/Math.SQRT2,width/Math.SQRT2,h,k,4,depth/width);
    }
    build(taper,box,quad);
    const count=triangles.length, verts=count*3;
    const bytes=Buffer.alloc(4+38+10+16*verts+20*count+8*16+64*count+32+3+35+24);
    let p=0;
    const text=s=>{bytes.write(s,p,31,'ascii');p+=32;};
    const i16=v=>{bytes.writeInt16LE(v,p);p+=2;};
    const flt=v=>{bytes.writeFloatLE(v,p);p+=4;};
    bytes.write('BMD',0);bytes[3]=10;p=4;text(name);
    [1,1,1,verts,count,16,count,0].forEach(i16);
    for (const {a,b,c} of triangles) for (const vertex of [a,b,c]) {
        i16(0);i16(0);vertex.forEach(flt);
    }
    triangles.forEach(({a,b,c},i)=>{
        const [x,y,z]=b.map((v,k)=>v-a[k]), [u,v,w]=c.map((v,k)=>v-a[k]);
        const n=[y*w-z*v,z*u-x*w,x*v-y*u], len=hypot(...n)||1;
        i16(0);i16(0);n.forEach(v=>flt(v/len));i16(i*3);i16(0);
    });
    for (let i=0;i<16;++i) {flt((i+.5)/16);flt(.5);}
    triangles.forEach(({color},i)=>{
        bytes[p]=3;p+=2;
        [i*3,i*3+1,i*3+2,0,i,i,i,0,color,color,color,0].forEach(i16);p+=38;
    });
    text('Bells.tga');i16(1);p++;p++;text('Root');i16(-1);p+=24;
    if (p!==bytes.length) throw Error('Unexpected mesh layout');
    const file=join(art,name+'.bmd');
    writeFileSync(file,bytes);
    return file;
}
function props() {
    png(join(art,'Bells.png'),256,32,x=>rgb(palette[floor(x/16)]));
    return [
        mesh('Lighthouse',(tube,box)=>{
            tube(0,0,-38,187,172,78,14,12);
            for (let i=0;i<5;i++) tube(0,0,40+i*90,146-i*10,136-i*10,90,i%2 ? 6 : 3,12);
            tube(0,0,490,120,158,26,5,12); tube(0,0,516,152,152,20,2,12);
            tube(0,0,536,89,89,122,9);
            for (let i=0;i<8;i++) {
                const a=(i+.5)*PI/4;
                tube(89*cos(a),89*sin(a),536,9,9,122,5,6);
                tube(145*cos(a),145*sin(a),536,5,5,39,5,5);
            }
            tube(0,0,658,132,126,18,5);tube(0,0,676,134,14,114,6);
            tube(0,0,790,12,4,106,2);box(48,0,835,94,5,50,6);
            box(0,-140,40,60,10,81,0);box(0,-145,65,21,5,34,8);
            for (const z of [239,396]) box(0, -138+(z-100)/9,z,22,18,36,5);
        }),
        mesh('Pine',(tube)=>{
            tube(0,0,-24,24,12,207,0);
            tube(0,0,54,112,16,137,10);
            tube(0,0,121,90,8,144,11);
            tube(0,0,196,63,0,123,12);
        }),
        mesh('Maple',(tube)=>{
            tube(0,0,-24,28,12,224,0);
            for (const [x,y,z,r,k] of [[-45,3,121,91,7],[38,20,145,86,6],[9,-42,165,76,6],[0,8,216,77,8]]) {
                tube(x,y,z,r*.48,r,57,k,7);tube(x,y,z+57,r,22,68,k,7);
            }
        }),
        mesh('House',(tube,box,quad)=>{
            box(0,0,-20,298,231,51,14);box(0,0,31,277,204,154,3);
            box(0,0,159,311,237,19,0);
            for (const s of [-1,1]) {
                box(126*s,0,31,14,216,143,0);box(84*s,-104,76,58,8,62,5);
                box(84*s,-109,80,48,5,51,9);box(84*s,-113,80,4,4,51,0);
                quad([-170,s*142,170],[170,s*142,170],[170,0,287],[-170,0,287],4);
                quad([s*171,-142,170],[s*171,0,287],[s*171,142,170],[s*171,0,170],5);
            }
            box(0,-103,31,54,9,101,0);box(0,0,281,353,17,14,5);
            box(76,45,199,34,34,99,7);box(76,45,298,44,44,12,3);
        }),
        mesh('Rail',(tube,box)=>{
            for(let x=-500;x<=500;x+=200) {
                box(x,0,-82,28,28,180,0);box(x,0,98,36,36,12,2);
                if (abs(x)===500) {box(x,0,110,27,27,47,9);tube(x,0,157,31,0,30,5,4);}
            }
            for (const z of [29,78]) box(0,0,z,1000,13,14,1);
        }),
        mesh('BellGate',(tube,box)=>{
            for(const x of [-145,145]) {
                box(x,0,-30,69,69,83,14);box(x,0,53,37,37,234,7);box(x,0,276,66,66,27,2);
            }
            box(0,0,240,362,31,22,6);box(0,0,302,425,66,23,5);box(0,0,325,383,42,18,4);
            tube(0,0,169,41,20,62,8);tube(0,0,157,48,48,12,2);tube(0,0,142,10,10,17,0);
        }),
        mesh('Reef',(tube)=>{
            tube(0,0,-45,132,91,118,14,6,.68);tube(0,0,73,91,25,55,15,6,.68);
            tube(95,18,-40,69,22,99,14,5,.82);
        })
    ];
}

function landscape() {
    const planes=Object.fromEntries(['Attr','Tile','Overlay','Blend','Height','Light'].map(k=>[k,[]]));
    const {Attr,Tile,Overlay,Blend,Height,Light}=planes;
    const square=(x,y)=>x*x+y*y, gauss=(x,y,r)=>Math.exp(-square(x,y)/(r*r));
    const monsters=[[92,110],[164,146],[98,159],[160,96]];
    const candidates=[], rocks=[], items=[];
    for (let y=0;y<256;y++) for(let x=0;x<256;x++) {
        const i=y*256+x, u=x-128,v=y-128, radius=hypot(u,v), a=Math.atan2(v,u);
        const ripples=sin(.3*u+.2*v)+sin(.45*v)+.55*cos(.5*u-.38*v);
        const coast=86+6*sin(3*a)+9*cos(5*a)+3*sin(9*a)+1.2*ripples-radius;
        const inner=11+.55*sin(6*a)-radius, outer=radius-21-1.6*sin(4*a);
        const axis=min(abs(u),abs(v)), bridge=axis<3 && radius>=11 && radius<=21;
        const margin=min(coast,max(inner,outer)), sea=margin<0 && !bridge;
        const loop=abs(radius-53-4*sin(3*a)-2*cos(5*a));
        const road=min(axis,loop)-2.4+.22*ripples;
        const ridge=max(gauss(u-33,v+11,15),gauss(u+18,v-35,12),gauss(u+56,v+40,19),gauss(u-41,v-48,11));
        const leafy=ridge+.19*sin(.1*u+.18*v)+.13*ripples;
        let z=103+clamp(road/6)*(105*ridge+6*ripples);
        if (radius<24) z=103;
        if (!bridge && !(radius<26 && axis<4)) z=24+(z-24)*clamp((margin+2.5)/6);
        if (bridge) z=103+8*sin((radius-11)*PI/10);
        Height[i]=round(clamp(z,0,255));
        Attr[i]=sea ? 4 : radius<10 ? 1 : 0;
        Tile[i]=sea ? 5 : bridge ? 6 : radius<=6 ? 4 : margin<3 ? 2 : ridge>.74 ? 7 : leafy>.38 ? 1 : 0;
        Overlay[i]=255;Blend[i]=0;
        if (!sea && !bridge && (margin>2 || radius<25) && radius>6 && road<1.6) {
            Overlay[i]=3;Blend[i]=round(255*clamp((1.6-road)/2.3));
        } else if (!sea && !bridge && margin>=3 && margin<6) {
            Overlay[i]=2;Blend[i]=round(230*(6-margin)/3);
        }
        const foam=clamp(1+margin/7), shadow=1-.18*ridge+.025*ripples;
        Light[i]=sea ? [90+157*foam,105+142*foam,156+94*foam] :
            [230*shadow,218*shadow,198*shadow];
        if (road>3 && radius>24 && margin>5 && monsters.every(([mx,my])=>hypot(mx-x,my-y)>6) &&
            random()<.04+.15*max(0,leafy)) candidates.push([x,y,ridge]);
        if (coast<1 && coast>-6 && random()<.042) rocks.push([x,y]);
    }
    function place(type,x,y,scale=1,angle=0,solid=true) {
        const i=round(y)*256+round(x);
        items.push({Type:type,X:x*100,Y:y*100,Z:Height[i]*1.5,RX:0,RY:0,RZ:angle,Scale:scale});
        if(solid) Attr[i]=4;
        const radius=type===0 ? 6 : type===3 ? 3 : 1.6;
        for(let b=-3;b<=8;b++)for(let a=-3;a<=8;a++) {
            const light=Light[i+a+b*256], intensity=1-.48*gauss(a-radius*.44,b-radius*.5,radius*.64);
            if (light) light.forEach((v,j)=>light[j]=v*intensity);
        }
    }
    place(0,125,132);
    for (const [x,y,angle] of [[122,125,80],[133,133,-25],[132,122,170]]) place(3,x,y,1,angle);
    for (const [x,y] of [[120,129],[121,133],[123,134],[128,136],[136,130],[135,124],[129,120],
                         [126,120],[124,121],[134,132],[132,135],[120,127]]) {
        place(random()<.35 ? 2 : 1,x,y,.75+random()*.5,random()*360);
    }
    for (const s of [-1,1]) for (const d of [-3,3]) {
        place(4,128+s*16,128+d,1,0,false);place(4,128+d,128+s*16,1,90,false);
    }
    for(const y of [65,191]) place(5,128,y,1.3,0,false);
    const occupied=new Set();
    for(const [x,y,ridge] of candidates) {
        if(occupied.has(x+256*y))continue;
        for(let v=-1;v<=1;v++)for(let u=-1;u<=1;u++)occupied.add(x+u+256*(y+v));
        place(ridge>.8 ? 6 : random()<.24 ? 2 : 1,x,y,.72+.83*random(),360*random());
    }
    for(const [x,y] of rocks) place(6,x,y,.7+random()*1.7,360*random());
    for(const [key,grid] of Object.entries(planes))png(join(layers,key+'.png'),256,256,(x,y)=>grid[x+256*y]);
    writeFileSync(join(layers,'Objects.xml'),'<ArrayOfMapObject>\n'+items.map(t=>record('MapObject',t)).join('\n')+'\n</ArrayOfMapObject>');
    return monsters;
}

// Only numeric fields enter these records. Keep entry, menu, name and ID allocated by Studio.
const record=(name,fields)=>'<'+name+'>'+Object.entries(fields).map(([k,v])=>'<'+k+'>'+v+'</'+k+'>').join('')+'</'+name+'>';
function settings(path,monsters) {
    const gates=studio('gates',path,'4').split(/\s+/).map(Number);
    if(gates.length!==4 || !gates.every(Number.isInteger))throw Error('Four free gate slots are required');
    const gate=(index,y,target=0)=>record('MapGate',{Id:gates[index],Kind:target?1:2,
        X:127,Y:y,X2:129,Y2:y+1,Target:target,Direction:0,Level:1});
    const links=[gate(0,65,gates[1]),gate(1,186),gate(2,190,gates[3]),gate(3,69)];
    const spawn=(x,y,kind,type)=>record('MapSpawn',{Kind:kind,Type:type,Radius:kind*3,
        X:x,Y:y,X2:x+kind*2,Y2:y+kind*2,Direction:kind?-1:3,Count:kind?4:1});
    const actors=[spawn(130,129,0,240),...monsters.map(([x,y],i)=>spawn(x,y,1,i%3))];
    const xml=readFileSync(path,'utf8');
    if(!xml.includes('</Gates>') || !/<Spawns\s*\/>/.test(xml))throw Error('Unexpected project schema');
    writeFileSync(path,xml.replace('</Gates>',links.join('\n')+'</Gates>')
        .replace(/<Spawns\s*\/>/,'<Spawns>'+actors.join('\n')+'</Spawns>'));
}

mkdirSync(root);mkdirSync(art);
const work=mkdtempSync(join(tmpdir(),'Windbell-'));
try {
    let step=0;
    const next=()=>join(work,(++step)+'.ttworld');
    let current=next();
    studio('new',current,'风铃屿','Windbell Isle');
    function add(command,slot,path) {
        const output=next();
        studio(command,current,String(slot),path,output);
        current=output;
    }
    for(let i=0;i<colors.length;i++) add('tile',i,paintTile(i));
    props().forEach((file,i)=>add('model',i,file));
    studio('unpack',current,layers);
    settings(current,landscape());
    studio('apply',current,layers,project);
    console.log(studio('check',project));
    studio('export',project,join(root,'Package'));
    console.log(project);
} finally {
    if (dirname(work)===resolve(tmpdir()) && work.startsWith(join(tmpdir(),'Windbell-'))) rmSync(work,{recursive:true});
}
