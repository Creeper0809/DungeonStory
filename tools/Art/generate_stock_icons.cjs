// Regenerates only the independent 32px inventory glyphs. Palette order matches Aseprite/shared/Palettes/base32.png.
const fs = require("node:fs"), path = require("node:path"), zlib = require("node:zlib");
const dir = path.resolve(__dirname, "../../Assets/Scripts/World/Presentation/Resources");
const palette = ("080609 1d0b0b 341c1a 3f3b3c 796c6d a6a3a4 cdd1d2 fdf3ed 762b24 994d42 a46c5f d18779 e69989 efaf9e f5c1af fad6c3 "+
                 "55291b 7c492e ae6b42 e3ad60 e4a46c f7d789 bf5a4e a55865 406942 8fc26c 567d95 609dcc 2c3d6a 493359 846aa9 db93a9")
    .split(" ").map(s => parseInt(s+"ff",16));
const keys = [], cells = [];
let tile;
function start(name) {keys.push("stock-"+name); tile = new Array(1024).fill(-1); cells.push(tile);}
function put(x,y,c) {if(x>=0 && x<32 && y>=0 && y<32) tile[y*32+x]=c;}
function box(c,x,y,w,h) {for(let i=0;i<w;i++)for(let j=0;j<h;j++)put(x+i,y+j,c);}
function oval(c,x,y,w,h) {
    for(let i=-w;i<=w;i++)for(let j=-h;j<=h;j++)if((i*i/(w+.4)**2+j*j/(h+.4)**2)<=1)put(x+i,y+j,c);
}
function poly(c,...points) {
    for(let y=0;y<32;y++) {
        const hits=[];
        for(let i=0,j=points.length-2;i<points.length;j=i,i+=2) {
            let [ax,ay,bx,by]=[points[i],points[i+1],points[j],points[j+1]];
            if((ay>y)!=(by>y))hits.push(Math.round(ax+(bx-ax)*(y-ay)/(by-ay)));
        }
        hits.sort((a,b)=>a-b);
        for(let i=0;i<hits.length;i+=2)box(c,hits[i],y,hits[i+1]-hits[i],1);
    }
}
function rim(c) {
    tile.slice().forEach((v,i)=>{
        if(v<0)return;
        for(let j of [i-32,i+32,i-1,i+1])if(tile[j]===-1)tile[j]=c;
    });
}
function crate(x,y,w,h){
    box(2,x,y,w,h); box(17,x+1,y+1,w-2,h-2);box(18,x+2,y+1,w-4,h-4);
    for(let i=4;i<w-2;i+=5)box(17,x+i,y+5,1,h-7);
    box(16,x+1,y+4,w-2,2);box(19,x+1,y+1,w-2,3);box(21,x+2,y+1,w-5,1);
    box(19,x+1,y+6,2,h-8);box(19,x+w-4,y+6,2,h-8);
    box(19,x+2,y+h-4,w-4,2);box(16,x+2,y+h-2,w-4,1);
    box(7,x+2,y+2,2,1);box(17,x+w-3,y+2,1,2);
}
start("all");
crate(3,4,22,21);box(16,5,11,2,2);box(21,5,11,2,1);box(20,8,13,3,3);box(21,5,18,2,2);
box(28,11,11,18,17);box(4,12,12,16,15);box(6,12,12,15,14);box(7,12,12,15,2);
for(let y of [14,18,22]){box(24,14,y,3,2);box(3,19,y,6,2);}
rim(1);
for(let active of [true,false]){
    start(active?"pin":"unpin");
    const [dk,mid,lt,shine]=active?[17,18,19,21]:[3,4,5,6];
    poly(4,3,29,13,15,17,19); poly(6,3,29,13,15,15,17);
    poly(dk,12,12,19,5,27,13,20,20);
    poly(mid,12,12,19,5,25,11,18,18);
    poly(lt,12,12,19,5,22,8,15,15);
    poly(shine,12,12,19,5,20,6,13,13);
    poly(dk,13,5,18,2,30,14,27,18);
    poly(mid,14,5,18,2,30,13,26,17);
    poly(lt,14,5,18,2,27,10,23,14);
    poly(shine,14,5,18,2,24,7,20,11);
    box(active?7:6,17,4,4,2);
    poly(dk,4,12,9,9,14,9,23,18,23,23,20,28);
    poly(mid,4,12,9,9,14,9,22,17,21,25,19,26);
    poly(lt,4,12,9,9,14,9,20,15,15,22);
    poly(shine,4,12,9,9,14,9,16,11,10,17);
    box(active?7:6,9,10,5,2);poly(dk,4,12,5,11,21,27,20,28);
    rim(1);
}
for(let name of ["open","fold","up","down"]){
    start(name);
    for(let i=0;i<13;i++)for(let j=i;j<26-i;j++){
        const c=i<2?7:i>9?4:(name==="up"||name==="down"?21:6);
        if(name==="fold")put(10+i,3+j,c);
        else put(3+j,name==="up"?21-i:10+i,c);
    }
    rim(3);rim(1);
}
start("food");
oval(16,16,23,13,5);oval(18,16,21,13,5);oval(24,16,19,13,4);
poly(25,4,20,3,13,10,17,13,14,14,20);
oval(8,20,12,7,8);oval(22,19,11,6,7);oval(12,17,9,3,4);box(13,15,7,3,4);box(7,16,7,2,2);
poly(24,19,6,22,2,28,2,25,6);box(25,23,3,4,2);
poly(16,4,20,8,12,14,10,21,14,24,18,21,22,11,24);
oval(18,14,17,9,5);oval(19,13,16,8,4);
for(let i of [10,15]){poly(18,i,13,i+2,13,i-1,18,i-3,18);box(21,i+2,13,2,2);}
box(21,6,23,12,2);box(19,18,23,6,2);rim(1);
start("raw");
poly(2,3,14,16,3,25,7,27,13,12,24,4,22);poly(17,3,14,16,3,24,7,26,12,12,22);
poly(18,3,14,16,3,23,6,10,17);poly(19,4,14,17,3,19,4,6,15);
oval(16,9,19,6,6);oval(19,9,18,5,5);oval(21,8,18,4,4);oval(18,9,18,3,3);oval(19,9,18,2,2);box(17,8,17,2,2);box(10,8,15,3,2);box(15,6,15,2,2);
poly(3,12,23,18,14,26,13,30,21,25,28,15,28);
poly(26,13,23,19,15,26,13,29,21,24,26,17,26);
poly(5,13,23,19,15,25,14,22,22,18,25);
poly(6,16,19,19,15,25,14,22,18);box(7,19,16,3,1);
poly(28,22,23,27,19,29,21,24,26);rim(1);
start("goods");
function bar(x,y,a,b,c,d){
    poly(3,x,y+4,x+6,y,x+12,y,x+15,y+8,x+9,y+12,x,y+12);
    poly(a,x+2,y+4,x+6,y+1,x+12,y+1,x+14,y+7,x+9,y+11,x+1,y+11);
    box(b,x+2,y+5,7,5);poly(c,x+2,y+4,x+6,y+1,x+12,y+1,x+8,y+5);
    box(d,x+2,y+4,5,1);
}
bar(3,15,8,9,19,21);bar(15,15,8,9,19,21);bar(9,5,28,26,6,7);box(11,6,21,4,2);box(11,18,21,4,2);
box(5,13,11,5,4);box(6,12,10,6,3);rim(1);
start("gear");
poly(28,3,19,6,9,12,5,20,5,26,9,29,19,26,24,17,29,5,23);
poly(26,5,19,7,9,12,6,20,6,25,9,27,20,15,23);
poly(5,5,18,7,10,12,6,20,6,24,10,24,18);
poly(6,6,15,8,10,13,6,17,6,13,14);
box(3,5,16,22,6);box(0,8,16,16,5);box(0,11,20,10,6);
poly(5,5,20,12,22,14,28,5,23);poly(6,6,20,10,21,11,23,6,22);
poly(26,26,20,20,22,18,28,26,24);
box(17,14,4,5,23);box(19,14,4,4,21);box(27,22,11,2,4);box(5,24,13,2,3);box(21,14,5,2,18);box(7,8,11,3,3);
rim(1);
start("med");
box(2,10,4,12,7);box(18,12,5,8,6);box(21,12,5,8,2);
box(28,9,9,14,4);box(6,10,9,12,2);
oval(28,16,20,11,9);oval(26,16,20,10,8);oval(6,15,19,9,7);
oval(8,16,21,8,6);oval(22,15,21,7,5);box(22,9,17,14,3);
box(7,8,16,2,4);box(7,10,14,3,2);box(12,11,23,2,2);box(14,10,15,4,2);box(23,20,22,3,2);box(31,20,16,2,2);
box(7,15,17,3,8);box(7,12,20,9,2);rim(1);
start("other");
poly(17,6,4,25,4,21,10,28,17,29,24,24,28,8,28,3,24,4,17,11,10);
poly(18,7,5,22,5,19,10,26,18,26,24,18,27,7,25,4,20,12,10);
poly(19,9,5,14,5,15,10,10,19,9,24,5,22,6,17,12,10);
box(16,9,9,14,4);box(21,10,10,12,2);
oval(29,18,20,7,7);oval(30,17,19,6,6);
for(let x of [13,17,21])box(7,x,18,2,2);
rim(1);
start("search");
poly(16,17,21,21,17,30,26,26,30);poly(18,19,21,21,19,29,26,26,29);poly(21,19,21,21,19,28,26,27,27);
oval(17,13,13,11,11);oval(19,13,12,10,10);oval(21,12,11,9,9);oval(28,13,13,8,8);oval(26,13,13,7,7);oval(27,12,12,6,6);
box(6,8,10,3,4);box(7,10,8,4,3);box(7,15,16,2,2);rim(1);


// Additional item glyphs share aliases within a family, never a runtime parser for item IDs.
const weapon="equipment-item:weapon:", dress="equipment-item:clothing:";
function glyph(name,ids,root="") {
    start(name);
    keys[keys.length-1] += " "+ids.split(" ").map(id=>"item/"+root+id).join(" ");
}
function diagonal(x,y,n,w,c) {for(let i=0;i<n;i++)box(c,x+i,y-i,w,w);}
function grip(){
    diagonal(3,25,16,4,16);diagonal(3,25,16,2,18);diagonal(5,23,4,1,21);
    box(17,5,25,4,2);box(19,4,25,2,1);
}
function steelTip(){
    poly(28,16,12,22,5,29,3,27,10,19,17);
    poly(26,16,12,22,5,29,3,22,12,19,15);
    poly(6,16,12,22,5,29,3,18,14);box(7,22,6,3,2);
}
function stringBow(cross){
    for(let i=0;i<23;i++)put(i+3,i+6,5);
    for(let i=0;i<=20;i++){
        const y=24-Math.round(Math.sqrt(400-i*i));
        box(17,4+i,y,4,4);box(19,4+i,y,2,2);
    }
    if(cross){grip();diagonal(10,18,14,4,16);diagonal(11,17,13,2,6);box(19,13,14,5,4);}
    else{box(16,16,8,5,4);box(21,8,4,6,1);box(21,24,17,1,5);}
    rim(2);
}
glyph("bow","shortbow longbow composite-bow rune-bow",weapon);stringBow(false);
glyph("crossbow","crossbow windlass-crossbow repeating-crossbow siege-arbalest",weapon);stringBow(true);
glyph("spear","spear javelin mana-lance",weapon);
keys[keys.length-1]+=" item/tool:line-harpoon";
grip();steelTip();box(9,14,13,5,5);box(21,14,13,4,2);rim(1);
glyph("axe","throwing-axe halberd blacksteel-poleaxe pollaxe",weapon);
grip();diagonal(13,15,11,4,18);
poly(28,9,5,21,7,26,12,28,23,21,21,13,13);
poly(5,9,5,19,7,25,12,28,21,21,19,13,12);
poly(6,10,6,15,7,24,16,28,21,21,19,12,11);
poly(7,10,6,16,12,25,19,20,18,12,11);box(3,16,8,5,5);box(21,17,9,2,2);rim(1);
glyph("hammer","mace warhammer",weapon);
grip();poly(3,8,9,15,2,29,16,22,23);
poly(26,9,9,15,3,28,16,22,22);poly(5,10,8,15,3,27,15,22,20);
poly(6,10,8,15,3,20,8,15,13);diagonal(15,12,6,3,28);diagonal(20,18,6,2,6);box(7,14,5,3,2);rim(1);
glyph("sword","longsword greatsword estoc falchion",weapon);
grip();diagonal(8,19,16,6,26);diagonal(8,19,17,3,6);steelTip();diagonal(10,17,14,1,7);
for(let i=0;i<12;i++){box(17,5+i,14+i,3,3);box(21,5+i,14+i,2,1);}
box(28,9,18,5,5);box(27,10,19,3,2);rim(1);
glyph("knife","dagger",weapon);
grip();steelTip();diagonal(12,15,6,5,5);diagonal(12,15,7,2,7);
for(let i=0;i<10;i++){box(17,8+i,12+i,4,4);box(19,8+i,12+i,3,2);}
box(21,10,14,3,2);rim(1);
function gun(short){
    poly(16,3,20,11,15,18,17,15,22,8,29,3,26);
    poly(18,3,20,12,15,15,18,9,22,4,26);
    box(19,4,20,5,2);box(3,3,24,5,3);
    diagonal(10,17,short?10:16,5,3);diagonal(10,17,short?10:16,3,26);diagonal(10,17,short?10:16,1,6);
    diagonal(12,19,short?5:11,2,17);box(19,11,15,5,5);box(21,12,15,3,2);
    const m=short?18:24;box(28,m,26-m,5,5);box(6,m,26-m,3,2);
    rim(1);
}
glyph("gun","handgonne arquebus matchlock-long-gun sniper-arquebus heavy-matchlock shotgun",weapon);gun(false);
glyph("pistol","matchlock-pistol",weapon);gun(true);
glyph("helmet","equipment-item:iron-helmet");
oval(28,15,15,12,11);oval(26,14,14,11,10);oval(5,14,13,10,8);
oval(6,12,11,6,5);box(7,9,9,4,2);box(28,3,15,24,8);box(0,4,17,22,5);
box(5,3,15,25,2);box(6,3,15,14,2);box(5,11,16,5,11);box(7,11,16,2,9);
box(26,19,21,7,6);box(5,19,21,4,5);rim(1);
glyph("cap","equipment-item:cloth-cap");
oval(8,16,16,12,10);oval(9,15,15,11,9);oval(22,14,13,8,7);box(12,9,9,5,2);
box(16,3,18,25,7);box(18,3,18,24,5);box(21,3,18,20,2);rim(1);
glyph("boot","shoes",dress);
poly(16,10,4,25,4,24,26,3,26,3,20,12,16);
poly(17,10,4,21,4,21,24,3,24,4,20,12,15);
box(18,12,7,5,12);box(19,12,9,2,6);box(18,4,20,10,3);box(19,6,19,5,2);
box(2,10,4,16,6);box(19,10,4,15,4);box(21,11,4,7,2);box(3,3,25,22,3);box(21,15,16,6,3);rim(1);
glyph("trousers","trousers",dress);
poly(28,7,3,25,3,27,28,18,28,16,15,13,28,4,28);
poly(26,7,6,23,6,25,25,18,25,16,12,13,13,11,25,5,25);
poly(27,8,7,12,7,8,24,6,24);box(27,18,9,3,8);box(17,7,4,18,4);box(21,14,4,5,4);rim(1);
function shirt(c1,c2,c3){
    poly(c1,8,5,23,5,29,12,26,17,23,15,24,27,8,27,9,15,5,17,2,12);
    poly(c2,8,5,22,5,28,11,26,14,21,12,22,24,9,24,9,12,5,15,3,11);
    box(c3,9,8,4,13);box(c3,6,8,4,3);box(c3,18,7,5,3);poly(3,11,5,21,5,16,11);
}
glyph("shirt","shirt",dress);shirt(26,27,6);rim(1);
glyph("coat","coat",dress);shirt(16,17,18);box(16,15,10,3,16);box(19,9,19,14,3);box(21,14,18,5,5);rim(1);
glyph("armor","equipment-item:armor:cuirass");shirt(28,26,5);box(6,8,7,4,5);box(6,19,9,4,4);box(28,9,16,14,2);box(21,14,14,4,6);box(19,9,23,13,2);rim(1);
glyph("underwear","underwear",dress);poly(17,4,8,28,8,27,17,20,23,12,23,5,17);poly(19,6,11,26,11,26,15,18,21,13,21,6,15);box(21,4,9,23,3);rim(1);
glyph("glove","equipment-item:weapon:powered-striking-gauntlet item:work-hand item:grip-assist");
box(28,9,12,18,13);box(26,9,12,16,11);
for(let x of [8,13,18,23]){box(3,x,5,5,11);box(5,x,5,4,9);box(6,x,5,3,4);}
poly(26,3,13,6,10,14,15,14,24,8,21);box(6,4,13,4,3);box(19,10,23,16,5);box(21,10,23,12,2);rim(1);
glyph("charm","equipment-item:ember-charm");oval(19,16,10,9,8);oval(-1,16,10,7,6);oval(17,16,20,8,8);oval(21,16,19,7,7);oval(8,16,19,5,5);oval(22,15,18,4,4);box(7,13,16,3,2);rim(1);

glyph("arrow","arrow arrow-bone arrow-iron arrow-rune arrow-steel incendiary-arrow","ammo:");
diagonal(3,26,23,2,18);diagonal(4,25,22,1,21);steelTip();
poly(9,4,21,12,15,12,21,5,27);poly(22,5,21,11,16,11,20,5,25);
poly(8,5,28,12,22,18,22,10,29);box(12,6,21,3,2);rim(1);
glyph("bolt","blacksteel-bolt bolt bolt-bone bolt-iron bolt-rune bolt-steel incendiary-bolt mana-disruptor-bolt tranquilizer-dart","ammo:");
diagonal(5,22,16,5,28);diagonal(5,22,16,3,26);diagonal(5,22,16,1,6);
poly(3,14,11,18,7,29,3,26,14,21,18);poly(5,15,11,19,7,29,3,21,17);poly(7,15,11,19,7,29,3,18,13);
box(19,5,20,4,5);box(21,8,23,5,4);rim(1);
glyph("cartridge","armor-piercing-cartridge paper-cartridge rune-cartridge scatter-cartridge smoke-cartridge signal-flare","ammo:");
for(let x of [5,16]){
    oval(17,x+5,10,4,7);oval(18,x+4,10,3,6);box(20,x+3,6,2,5);
    box(17,x+1,12,9,14);box(19,x+1,12,7,13);box(21,x+2,12,3,12);
    box(7,x+2,12,3,3);box(19,x,25,11,3);box(21,x+1,25,5,2);
}
rim(1);
glyph("charge","blasting-charge trap-canister","ammo:");box(18,14,4,4,9);box(21,16,3,5,3);
oval(3,15,18,11,10);oval(28,14,17,10,9);oval(26,12,15,7,6);box(6,8,12,4,3);box(8,5,17,21,6);box(22,5,17,17,4);rim(1);
glyph("wrap","item:wound-dressing item:withdrawal-care");
box(5,8,17,22,9);box(6,8,17,21,6);box(7,22,17,6,2);box(5,20,17,2,6);
oval(4,13,15,10,10);oval(5,12,14,9,9);oval(7,10,14,7,9);oval(5,10,14,5,6);oval(6,10,14,4,5);
oval(4,10,14,3,3);oval(3,10,14,2,2);rim(1);
glyph("potion","item:immunosuppressant item:stimulant item:stimulant-antidote");
box(17,11,3,10,6);box(19,11,3,7,3);box(6,10,8,12,6);box(5,7,13,18,15);box(6,7,14,16,12);
box(28,9,16,14,10);box(27,9,16,12,8);box(6,10,17,9,1);box(7,9,14,3,7);box(7,13,9,3,4);rim(1);
glyph("needle","item:contact-fever-vaccine");diagonal(3,28,10,1,6);diagonal(9,18,12,6,26);diagonal(10,17,10,5,6);
diagonal(12,16,7,3,27);diagonal(20,9,7,3,5);
for(let i=0;i<9;i++){box(5,16+i,6+i,2,2);box(6,20+i,2+i,2,2);}rim(1);
glyph("splint","item:splint");
for(let x of [9,17]){box(17,x,4,6,24);box(19,x,4,4,22);box(21,x,5,2,18);}
for(let y of [8,19]){box(5,7,y,18,5);box(7,7,y,14,3);}rim(1);
glyph("organ","item:preserved-left-lung item:black-sinew");
poly(8,6,25,7,15,16,4,22,4,26,14,24,23,13,27);oval(9,17,16,8,9);oval(22,15,16,6,7);oval(12,14,14,4,4);
diagonal(8,21,9,2,23);box(14,13,11,3,3);rim(1);
glyph("bone","resource:bone");
diagonal(5,21,16,6,5);diagonal(6,20,15,4,6);
for(let [x,y] of [[7,20],[12,25],[20,7],[25,12]]){oval(5,x,y,4,4);oval(6,x-1,y-1,3,3);box(7,x-2,y-2,3,2);}rim(1);
glyph("wool","resource:wool");
for(let [x,y] of [[10,20],[21,20],[9,14],[22,13],[16,10],[16,18]]){
    oval(5,x,y,7,6);oval(6,x-1,y-1,6,5);oval(7,x-2,y-2,4,3);
}
rim(3);
glyph("hide","material:leather material:rune-leather");
poly(16,4,6,10,4,15,9,23,4,28,7,24,14,28,24,21,27,16,24,7,28,4,25,9,16);
poly(17,5,6,10,5,15,10,23,5,27,7,22,14,26,22,21,25,16,22,7,26,6,24,11,16);
poly(18,9,8,16,11,23,7,19,14,23,21,16,18,8,24,13,15);box(19,12,12,4,2);rim(1);
function roll(shade,main,light){
    poly(shade,4,16,16,5,25,6,29,12,17,26,4,26);
    poly(main,6,16,16,6,24,6,27,12,15,24,6,24);
    diagonal(9,14,9,4,light);oval(shade,10,20,7,7);oval(light,10,20,6,5);oval(main,10,20,4,4);oval(shade,10,20,2,2);rim(1);
}
glyph("silk","material:dreamweave");roll(29,30,31);
glyph("fabric","quest:red-cloth");roll(8,22,12);
function ingot(a,b,c,d){
    poly(a,3,16,17,7,26,7,29,16,15,25,3,25);
    poly(b,4,17,15,17,14,23,4,23);
    poly(c,4,16,17,7,26,7,14,17);poly(d,6,15,17,7,21,7,10,16);
    poly(b,17,17,26,11,27,14,18,21);box(c,4,17,2,5);rim(1);
}
glyph("steel","material:iron-ingot material:steel-ingot");ingot(3,26,6,7);
glyph("blacksteel","material:blacksteel-ingot");ingot(0,28,26,5);
glyph("gold","material:gold-ingot");ingot(17,18,19,21);
glyph("vase","quest:table-vase");box(26,10,4,12,9);box(6,11,4,7,8);box(19,9,4,14,3);
oval(28,16,19,10,9);oval(26,15,18,9,8);oval(27,14,17,7,7);box(19,7,20,18,3);box(21,7,20,11,2);box(7,9,14,3,4);rim(1);
glyph("locket","item:bedside-keepsake");oval(17,16,7,5,4);oval(-1,16,7,3,2);oval(18,16,19,10,10);oval(21,15,18,9,9);oval(9,15,18,7,7);
oval(12,12,16,3,3);oval(12,18,16,3,3);poly(12,10,17,21,17,15,23);rim(1);
glyph("waste","sewage-sludge raw-feces");
for(let [x,y,w] of [[16,22,13],[15,17,10],[17,12,7],[16,8,4]]){oval(16,x,y,w,4);oval(17,x-1,y-1,w-1,3);box(18,x-3,y-2,4,1);}
rim(1);
function magic(core,edge){
    diagonal(4,25,17,3,17);diagonal(4,25,16,1,19);
    oval(18,19,13,10,10);oval(21,18,12,9,9);oval(29,19,12,7,8);
    poly(edge,13,12,19,4,25,12,19,20);poly(core,13,12,19,5,19,17);
    box(7,17,9,3,3);rim(1);
}
glyph("arcane","corrosion bleeding knockback stun freeze flame shock darkness fear","weapon:composed-");magic(31,30);
glyph("sunrod","arson radiance interference capture","weapon:purification-");magic(7,19);

glyph("runeblade","rune-blade",weapon);
grip();poly(29,8,17,22,4,29,3,28,10,15,24);
poly(30,9,17,22,4,29,3,27,10,15,22);
poly(31,10,17,22,5,29,3,12,20);
diagonal(12,18,12,1,7);box(7,20,8,3,3);
for(let i=0;i<12;i++){box(17,5+i,14+i,3,3);box(21,5+i,14+i,2,1);}
oval(29,11,20,4,4);oval(30,11,20,3,3);box(31,9,18,3,3);box(7,9,18,2,2);rim(1);

const cols=7, width=cols*32, height=32*Math.ceil(keys.length/cols);
const pixels=Buffer.alloc(height*(1+width*4));
cells.forEach((cell,index)=>cell.forEach((color,i)=>{
    if(color<0)return;
    const x=index%cols*32+i%32, y=Math.floor(index/cols)*32+Math.floor(i/32);
    pixels.writeUInt32BE(palette[color],y*(1+width*4)+1+4*x);
}));
function chunk(name,data){
    const bytes=Buffer.alloc(data.length+12);
    bytes.writeUInt32BE(data.length);bytes.write(name,4);data.copy(bytes,8);
    bytes.writeUInt32BE(zlib.crc32(bytes.subarray(4,-4)),bytes.length-4);
    return bytes;
}
const hdr=Buffer.alloc(13);
hdr.writeUInt32BE(width);hdr.writeUInt32BE(height,4);hdr[8]=8;hdr[9]=6;
const png=Buffer.concat([Buffer.from("89504e470d0a1a0a","hex"),chunk("IHDR",hdr),
    chunk("IDAT",zlib.deflateSync(pixels,{level:9})),chunk("IEND",Buffer.alloc(0))]);
fs.writeFileSync(path.join(dir,"StockIcons.png"),png);
fs.writeFileSync(path.join(dir,"StockIconKeys.txt"),keys.join("\n")+"\n");
