#!/usr/bin/env python3
"""The sample cards' pictures, from docs/mockups/cards.html into UnityProject/Assets/CivSim/Resources/Cards (needs Google Chrome).
   tools/card_art.py            all of them
   tools/card_art.py wolf heat  only these"""
import concurrent.futures, pathlib, re, subprocess, sys, tempfile, uuid

root = pathlib.Path(__file__).resolve().parent.parent
out = root / 'UnityProject/Assets/CivSim/Resources/Cards'
chrome = '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'
names = ('layer0 layer1 layer2 layer3 layer4 layer5 layer6 backC plague glow backP seer backS '
         'wolf shards backK fist heat backR lampback lampfore backL').split()
# Runs at the end of the mock-up's own script and leaves one picture on the page.
job = r'''
const job=location.hash.slice(1),root=document.documentElement;
root.style.background=document.body.style.background='transparent';
const lay=h=>{document.body.innerHTML='<div id="o" style="position:fixed;left:0;top:0;width:720px;height:1008px;container-type:inline-size;overflow:hidden">'+h+'</div>'};
const backs={backS:seer,backP:plague,backC:caravan,backK:wolf,backR:fist,backL:deco},whole={seer,plague,wolf,fist};
if(backs[job]){const d=[...fresh,...third].find(q=>q.s==backs[job]);
lay(`<div class="face back" style="transform:none;border-radius:0;background:${d.bg};color:${d.ink}"><strong style="font-family:'${d.f2}',serif">${d.t}</strong><i>${d.k}</i>${d.b.map(p=>`<span>${p}</span>`).join('')}<small>${d.f}</small></div>`)}
else if(whole[job])lay(whole[job]);
else if(job=='glow')lay(glow.replace('<i class="dark"></i>',''));
else if(job=='heat'){root.style.setProperty('--x','.5');lay(heat)}
// each shard's colour (red), strength (green) and way round (blue), for the shader to turn
else if(job=='shards')lay(shards.replace(/style="fill:hsl\(calc\(var\(--x\)\*(-?\d+)deg \+ var\(--y\)\*200deg \+ (\d+)deg\) 95% 62%\)" opacity="([\d.]+)"/g,(m,k,h,o)=>`shape-rendering="crispEdges" fill="rgb(${Math.round(h/360*255)},${Math.round(o*255)},${k>0?255:0})"`));
// the lighthouse in two: what lies behind its beam, and what stands before it
else if(job=='lampback'||job=='lampfore'){lay(deco);const v=document.querySelector('#o svg'),g=v.querySelector('g'),k=[...g.children],n=k.findIndex(e=>e.style.transform),fore=job=='lampfore';
k.forEach((e,i)=>{if(fore?i<=n:i>=n)e.remove()});[...v.children].forEach(e=>{if(e.tagName!='defs'&&e!=g&&(e.tagName=='rect')==fore)e.remove()})}
else{lay(caravan);[...document.querySelector('#o svg').children].filter(e=>e.tagName!='defs').forEach((e,i)=>{if(Math.min(i,6)!=+job.slice(5))e.remove()})}
document.querySelectorAll('#o svg').forEach(e=>{e.style.width='720px';e.style.height='1008px'});
'''
page = (root / 'docs/mockups/cards.html').read_text()
end = '}\n</script></body>'
assert page.count(end) == 1, 'the mock-up has changed: where does its script end?'
page = page.replace(end, job + end)

def draw(tmp, name):
    png = out / (name + '.png')
    subprocess.run([chrome, '--headless=new', f'--user-data-dir={tmp}/{name}', '--default-background-color=00000000', '--hide-scrollbars',
                    '--window-size=720,1008', '--virtual-time-budget=6000', f'--screenshot={png}', f'file://{tmp}/page.html#{name}'],
                   check=True, capture_output=True, timeout=60)
    meta = out / (name + '.png.meta')
    if not meta.exists(): # the import settings of the others, under an id of its own
        meta.write_text(re.sub(r'guid: \w+', 'guid: ' + uuid.uuid4().hex, (out / 'seer.png.meta').read_text(), count=1))
    return name

with tempfile.TemporaryDirectory() as tmp:
    pathlib.Path(tmp, 'page.html').write_text(page)
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        for name in pool.map(lambda n: draw(tmp, n), sys.argv[1:] or names): print(name)
