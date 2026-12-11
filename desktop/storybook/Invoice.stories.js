import {scene} from "./components.js";
import "./redesign.css";
import "./invoice.css";

export default { title: "Code Flow/Invoice review" };

import demo from "./invoice.fixture.js";

function invoiceReview(shared=false) {
  const root = scene(document.createDocumentFragment());
  root.classList.add("invoice-review");
  root.textContent = "Opening saved review…";
  fetch("./invoice.json").then(response => response.ok ? response.json() : demo).catch(() => demo).then(saved => {
    const data = saved?.stages ? saved : demo;
    const stages = data.stages;
    const groups = [1, 2, 0].map((flow, index) => data.flows[flow].graph.nodes.map((node, id) =>
      ({...node, flow, nodeIndex:id, index, edges: data.flows[flow].graph.edges.filter(edge => edge.from === node.id)})));
    groups.push(data.files.map(file => ({...file, index:3, title:file.path.split("/").slice(-2).join("/"), anchors:[]})));
    for (let i=0;i<3;i++) {
      const visited=new Set(), nodes=groups[i];
      function visit(n){
        if(!n||visited.has(n))return;
        visited.add(n);
        n.edges.filter(e=>e.kind==="call").sort((a,b)=>(a.fromAnchor??Infinity)-(b.fromAnchor??Infinity)).forEach(e=>visit(nodes.find(t=>t.id===e.to)));
      }
      nodes.forEach(visit);
      groups[i]=[...visited];
    }
    const items = groups.flat();
    const reviewed = new Set();
    let current = 0;
    let step = 0;
    let finding;
    const escape = text => String(text).replaceAll("&","&amp;").replaceAll("<","&lt;").replaceAll(">","&gt;");
    function header() {
      root.innerHTML = '<header class="invoice-bar"><button>Code Flow &nbsp; / &nbsp; #' + escape(data.number) + '</button><span>' + escape(data.author) + ' · ' +
        escape(data.head.slice(0,10)) + '</span><strong>' + reviewed.size + ' / ' + items.length + ' reviewed</strong></header>';
      root.querySelector("button").onclick = overview;
    }
    function overview() {
      root.scrollTop=0;
      header();
      root.insertAdjacentHTML("beforeend", `
        <div class="invoice-plan">
          <h1>${escape(data.title)}</h1>
          <p>${escape(data.lead)}</p>
          <div class="invoice-example"><strong>One invoice, before and after</strong>
          <p>${escape(data.example)}</p>
          <small>${escape(data.note)}</small></div>
          <div class="review-heading"><h2>Review path</h2><button class="go">${reviewed.size === items.length ? "Review complete" : reviewed.size ? "Resume review" : "Review by flow"} →</button></div>
          <section class="invoice-path"></section>
          <details><summary>${data.findings.length} automatic review ${data.findings.length===1?"finding":"findings"}</summary></details>
        </div>`);
      root.querySelector(".go").onclick = () => open(current,step);
      stages.forEach(([title,description], i) => {
        const button = document.createElement("button");
        button.innerHTML = `<b>${i+1}</b><span><strong>${escape(title)}</strong><small>${escape(description)}</small></span><em>${groups[i].length} ${i===3?"files":"boxes"} →</em>`;
        button.onclick = () => open(items.indexOf(groups[i][0]));
        root.querySelector(".invoice-path").append(button);
      });
      for (const issue of data.findings) {
        const button = document.createElement("button");
        button.textContent = issue.title + " →";
        button.onclick = () => open(items.findIndex(item => item.flow === issue.target.flow && item.nodeIndex === issue.target.node), issue.target.step ?? 0, issue);
        root.querySelector("details").append(button);
      }
    }
    const changed = {};
    for (const [file,patch] of Object.entries(data.patches || {})) {
      let line;
      changed[file] = new Set();
      for (const row of patch.split("\n")) {
        const hunk = row.match(/^@@ .*?\+(\d+)/);
        if (hunk) line = Number(hunk[1]);
        else if (line && row.startsWith("+")) changed[file].add(line++);
        else if (line && row.startsWith(" ")) line++;
      }
    }
    let zoom=.85, source=false, lastGroup=-1, panX=0,panY=0;
    function open(index, line=0, issue, keep=false) {
      const old = root.querySelector(".atlas");
      const previousWidth=old?.clientWidth;
      if(old){panX=old.scrollLeft;panY=old.scrollTop}
      current=Math.max(0,Math.min(index,items.length-1));
      const item=items[current], group=groups[item.index], fileMode=item.index===3;
      step=Math.max(0,Math.min(line,item.anchors.length-1));
      finding=issue;
      if(issue && !keep) source=true;
      header();
      root.insertAdjacentHTML("beforeend",`
        <div class="invoice-work">
          <div class="route-tools">
            <select aria-label="Flow">${stages.map(([title],i)=>`<option ${i===item.index?"selected":""}>${i+1}  ·  ${escape(title)}</option>`).join("")}</select>
            <span class="route-key">→ Call</span><span class="return-key">⇠ Return</span>
            <button data-a="minus">−</button><button data-a="zoom">${Math.round(zoom*100)}%</button><button data-a="plus">+</button><button data-a="fit">Fit</button>
            <button data-a="source">${source?"Hide source":"Show source"}</button>
            <button data-a="prev">←</button><button data-a="next">→</button>
            <button class="go" data-a="approve">${reviewed.has(item)?"Undo approval":"Approve & advance"}</button>
          </div>
          <div class="route-desc">${escape(stages[item.index][1])}</div>
          <div class="route-body">
            <div class="atlas" tabindex="0"><div class="paper"><svg xmlns="http://www.w3.org/2000/svg"></svg></div></div>
            ${source?'<main></main>':""}
          </div>
          <div class="route-foot"><strong>${escape(item.title)}</strong><span>← → Boxes　 J K Steps　 Space / V Approve　 S Source　 Drag to pan</span></div>
        </div>`);
      const q=s=>root.querySelector(s), atlas=q(".atlas"), paper=q(".paper");
      const action=(a,fn)=>q('[data-a="'+a+'"]').onclick=fn;
      q("select").onchange=e=>open(items.indexOf(groups[e.target.selectedIndex][0]));
      action("prev",()=>open(current-1));action("next",()=>open(current+1));action("approve",toggle);
      action("source",()=>{source=!source;open(current,step,finding,true)});
      const cards=new Map(), width=340, stride=428;
      const bottoms=[], positions=[];
      for(const entry of group){
        const i=group.indexOf(entry), active=entry===item;
        const col=fileMode?i%2:entry.depth;
        const card=document.createElement("article");
        card.className="station"+(active?" active":"")+(reviewed.has(entry)?" done":"");
        const flag=data.findings.find(f=>entry.flow===f.target.flow && entry.nodeIndex===f.target.node);
        const title=escape(entry.title);
        card.innerHTML=`<button class="station-title">${reviewed.has(entry)?"✓ ":""}${title}</button>
          <div class="station-file">${escape((entry.file||entry.path).split("/").pop())}</div>
          ${fileMode?"":'<p>'+escape(entry.summary)+'</p>'}`;
        card.querySelector("button").onclick=()=>open(items.indexOf(entry));
        entry.anchors.forEach((a,j)=>{
          const btn=document.createElement("button"), add=changed[entry.file]?.has(a.line);
          btn.className="step-row"+(active&&step===j?" picked":"");
          btn.innerHTML=`<span class="${add?"added":""}">${add?"+":""}${a.line}</span><b>${escape(a.kind)}</b><span>${escape(a.show)}</span>`;
          btn.onclick=()=>open(items.indexOf(entry),j);
          card.append(btn);
        });
        if(flag){
          const btn=document.createElement("button");btn.className="issue";
          btn.textContent=flag.title;btn.onclick=()=>open(items.indexOf(entry),flag.target.step||0,flag);card.append(btn);
        }
        if(fileMode){const pre=document.createElement("pre");pre.textContent=entry.patch;card.append(pre)}
        const returns=entry.edges?.filter(e=>e.kind==="return")||[];
        for(const e of returns){
          const btn=document.createElement("button");btn.className="outcome";
          btn.textContent="↩ "+e.label+" → "+e.to;
          const parent=group.find(n=>n.id===e.to);
          btn.onclick=()=>open(items.indexOf(parent),parent.edges.find(a=>a.to===entry.id)?.fromAnchor||0);
          card.append(btn);
        }
        paper.append(card);
        const x=42+col*stride;
        let y=bottoms[col]||26;
        if(entry.id==="Resolve severity")y=220;
        card.style.left=x+"px";card.style.top=y+"px";
        bottoms[col]=y+card.offsetHeight+36;
        const pos={x,y,card,entry};positions.push(pos);cards.set(entry.id,pos);
      }
      const w=Math.max(...positions.map(p=>p.x))+width+44,h=Math.max(...bottoms);
      paper.style.width=w+"px";paper.style.height=h+"px";
      const svg=q("svg");
      let lines="", links=[];
      const lanes=new Map(), ports=new Map();
      for(const p of positions){
        for(const e of p.entry.edges||[]){
          const t=cards.get(e.to), ret=e.kind==="return", same=t.x===p.x;
          const row=ret?[...p.card.querySelectorAll(".outcome")][p.entry.edges.filter(a=>a.kind==="return").indexOf(e)]:p.card.querySelectorAll(".step-row")[e.fromAnchor];
          const hot=p.entry===item||t.entry===item;
          const sy=p.y+(row?row.offsetTop+row.offsetHeight/2:p.card.offsetHeight-20);
          const sx=p.x+(ret?0:width),tx=t.x+(ret?width:0);
          const port=t.entry.id+ret+same;
          const slot=ports.get(port)||0;
          ports.set(port,slot+1);
          const ty=t.y+(ret?48:18)+slot*12;
          const channel=sx+":"+ret;
          const count=lanes.get(channel)||0;
          lanes.set(channel,count+1);
          const lane=sx+(ret?-1:1)*(13+count*7);
          const end=same?t.x+(ret?0:width):tx;
          const color=ret?"var(--return)":"var(--call)";
          const d="M"+sx+" "+sy+" H"+lane+" V"+ty+" H"+end;
          const id=links.length;
          lines+=`<g data-link="${id}" opacity="${hot?1:.72}" stroke="${color}" fill="none"><title>${escape(e.label)}</title><path d="${d}" stroke-width="14" stroke="transparent"/><path d="${d}" stroke-width="${hot?2.7:1.9}" ${ret?'stroke-dasharray="6 4"':""}/><circle cx="${sx}" cy="${sy}" r="3.5" fill="${color}"/><path d="M${end} ${ty} l${end>lane?-9:9} -5 v10Z" fill="${color}"/></g>`;
          links.push(()=>open(items.indexOf(t.entry),ret?t.entry.edges.find(a=>a.to===p.entry.id)?.fromAnchor||0:0));
        }
      }
      svg.innerHTML=lines;
      svg.querySelectorAll("g").forEach((el,i)=>el.onclick=links[i]);
      const focus=positions.find(p=>p.entry===item);
      function scale(z,fit=false){
        zoom=Math.min(1.5,Math.max(.15,z));paper.style.zoom=zoom;
        q('[data-a="zoom"]').textContent=Math.round(zoom*100)+"%";
        if(fit)atlas.scrollTo(0,0);
        else reveal(false);
      }
      function reveal(smooth){
        const row=focus.card.querySelector(".picked")||focus.card;
        const top=step?focus.y+row.offsetTop:focus.y;
        const bottom=step?top+row.offsetHeight:focus.y+Math.min(focus.card.offsetHeight,atlas.clientHeight/zoom-38);
        const adjust=(a,b,pos,size)=>a*zoom<pos+10?a*zoom-18:b*zoom>pos+size-10?b*zoom-size+18:pos;
        atlas.scrollTo({left:adjust(focus.x,focus.x+width,atlas.scrollLeft,atlas.clientWidth),top:adjust(top,bottom,atlas.scrollTop,atlas.clientHeight),behavior:smooth&&!matchMedia("(prefers-reduced-motion: reduce)").matches?"smooth":"instant"});
      }
      paper.style.zoom=zoom;
      if(source){
        const m=q("main"),a=item.anchors[step];
        m.innerHTML=`<h2>${escape(a?.show||item.title)}</h2>${issue?"<aside><strong>"+escape(issue.title)+"</strong><p>"+escape(issue.detail)+"</p></aside>":""}<code>${escape(item.file||item.path)}</code><pre></pre>`;
        if(a){
          const start=Math.max(0,a.line-9);
          m.querySelector("pre").innerHTML=data.sources[item.file].slice(start,a.line+9).map((text,i)=>{
            const n=start+i+1;return '<span class="'+(n===a.line?"marked":"")+'">'+(changed[item.file]?.has(n)?"+":" ")+String(n).padStart(4)+"   "+escape(text)+"</span>";
          }).join("");
          const details=document.createElement("details");details.innerHTML="<summary>Full file diff</summary><pre></pre>";details.querySelector("pre").textContent=data.patches?.[item.file]||"";m.append(details);
        }else m.querySelector("pre").textContent=item.patch;
      }
      action("minus",()=>scale(zoom-.1));action("plus",()=>scale(zoom+.1));action("zoom",()=>scale(.85));
      action("fit",()=>scale(Math.min(atlas.clientWidth/w,atlas.clientHeight/h),true));
      let drag;
      atlas.onpointerdown=e=>{if(e.target.closest("button,g"))return;drag=[e.clientX,e.clientY,atlas.scrollLeft,atlas.scrollTop];atlas.setPointerCapture(e.pointerId)};
      atlas.onpointermove=e=>{if(drag)atlas.scrollTo(drag[2]+drag[0]-e.clientX,drag[3]+drag[1]-e.clientY)};
      atlas.onlostpointercapture=()=>drag=null;
      atlas.focus({preventScroll:true});
      if(lastGroup===item.index)atlas.scrollTo(panX,panY);
      reveal(lastGroup===item.index && previousWidth===atlas.clientWidth);lastGroup=item.index;
    }

    function toggle() {
      if (reviewed.has(items[current])) {
        reviewed.delete(items[current]);
        open(current,step,finding);
      } else {
        reviewed.add(items[current]);
        if (reviewed.size === items.length) return overview();
        open(current+1);
      }
    }
    root.onkeydown = event => {
      if (!root.querySelector(".invoice-work") || event.target.closest("select,button") || event.repeat || event.ctrlKey || event.metaKey) return;
      const key = event.key.toLowerCase();
      if (key==="s") root.querySelector('[data-a="source"]').click();
      else if (key==="v" || key===" ") toggle();
      else if (key==="arrowright") open(current+1);
      else if (key==="arrowleft") open(current-1);
      else if (key==="j" || key==="arrowdown") step+1<items[current].anchors.length ? open(current,step+1) : open(current+1);
      else if (key==="k" || key==="arrowup") step ? open(current,step-1) : open(current-1,(items[current-1]?.anchors.length || 1)-1);
      else return;
      event.preventDefault();
    };
    if(shared) open(items.findIndex(n=>n.id==="Resolve severity"),1); else overview();
  }).catch(error => {root.textContent="Could not open the local invoice fixture. "+error.message;});
  return root;
}
export const InvoiceOverview = {render:()=>invoiceReview()};


export const SharedSeverityMap = {render:()=>invoiceReview(true)};
