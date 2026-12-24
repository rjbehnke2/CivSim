const SEASON='Spring Summer Autumn Winter'.split(' ');
const site={},town={},pol={},bel={};
D.sites.forEach(s=>site[s.Id]=s);D.towns.forEach(t=>town[t.Id]=t);D.polities.forEach(p=>pol[p.Id]=p);D.beliefs.forEach(b=>bel[b.Id]=b.Name);
const fmt=n=>Math.round(n).toLocaleString('en-US');
const SEL=26, PEND=D.scenario.end;
// project: box {x,y,w,h}; optional disc mapping
function projector(b,disc){return s=>{let u=s.X/8.62,v=1-s.Y/8.68; if(disc){let a=(u*2-1)*.97,c=(v*2-1)*.97;let x=a*Math.sqrt(1-c*c/2),y=c*Math.sqrt(1-a*a/2);u=(x+1)/2;v=(y+1)/2;}return [b.x+u*b.w,b.y+v*b.h];}}
function clip(poly,mx,my,nx,ny){const o=[];for(let i=0;i<poly.length;i++){const a=poly[i],b=poly[(i+1)%poly.length];const da=(a[0]-mx)*nx+(a[1]-my)*ny,db=(b[0]-mx)*nx+(b[1]-my)*ny;if(da<=0)o.push(a);if((da<0&&db>0)||(da>0&&db<0)){const t=da/(da-db);o.push([a[0]+t*(b[0]-a[0]),a[1]+t*(b[1]-a[1])]);}}return o;}
function cells(P,R){const out={};const ids=Object.keys(site);ids.forEach(i=>{const p=P(site[i]);let c=[];for(let k=0;k<28;k++)c.push([p[0]+R*Math.cos(k/28*6.2832),p[1]+R*Math.sin(k/28*6.2832)]);ids.forEach(j=>{if(i==j||!c.length)return;const q=P(site[j]);const nx=q[0]-p[0],ny=q[1]-p[1];if(nx*nx+ny*ny>4*R*R)return;c=clip(c,(p[0]+q[0])/2,(p[1]+q[1])/2,nx,ny);});out[i]=c;});return out;}
const pts=c=>c.map(p=>p[0].toFixed(1)+','+p[1].toFixed(1)).join(' ');
const pr=t=>P(site[t.site]);
function centroid(p){let x=0,y=0,n=0;p.Members.forEach(m=>{const t=town[m];if(!t)return;const q=P(site[t.site]);x+=q[0];y+=q[1];n++});return[x/n,y/n];}
// greedy labels
const boxes=[];
let okBox=b=>true;function free(b){return okBox(b)&&!boxes.some(o=>b[0]<o[2]&&b[2]>o[0]&&b[1]<o[3]&&b[3]>o[1]);}
function block(x0,y0,x1,y1){boxes.push([x0,y0,x1,y1]);}
function place(x,y,r,w,h,force){const g=4;const c=[[x+r+g,y-h/2,'start'],[x-r-g-w,y-h/2,'end'],[x-w/2,y+r+g,'middle'],[x-w/2,y-r-g-h,'middle']];for(const [bx,by,a] of c){const b=[bx,by,bx+w,by+h];if(free(b)){boxes.push(b);return{x:a=='start'?bx:a=='end'?bx+w:bx+w/2,y:by+h*.78,a};}}return force?{x:x+r+g,y:y+h*.3,a:'start'}:null;}
function path(vals,x,y,w,h,min,max,area){min??=Math.min(...vals);max??=Math.max(...vals);let d=vals.map((v,i)=>(i?'L':'M')+(x+i/(vals.length-1)*w).toFixed(1)+' '+(y+h-(v-min)/(max-min)*h).toFixed(1)).join('');return area?d+`L${x+w} ${y+h}L${x} ${y+h}Z`:d;}
const ord=D.polities.slice().sort((a,b)=>b.Members.length-a.Members.length);
const short=n=>n.replace(/^the /,'');
const core=n=>n.replace(/^the /,'').replace(/^(chiefdom|kingdom|holy realm) of /,'').replace(/ league$/,'');
