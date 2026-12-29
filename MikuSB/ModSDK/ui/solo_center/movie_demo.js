/* 仅供作者检查布局。没有可播放文件，不保存开关。 */
(() => {
 const root=document.querySelector("#preview"), manager=location.search.includes("mode=manager");
 const movie=(name,pool,kind="role",alt=false)=>({label:name,kind,variant:alt?"和谐版":"主版本",
    subtitle:pool+"　·　"+(kind==="role"?"角色":"武器")+"共鸣　·　"+(alt?"和谐版":"主版本"),
    detail:alt?"在播放器中可切换至主版。":"选中后从头播放，不进入招募界面。",action:"播放 CG"});
 const roles=["卜卜 · 灵鉴","克罗瑞娜 · 绯月","安卡希雅 · 时之重奏","芙提雅 · 驰掣","恩雅 · 澜风","芬妮 · 澄意","肴 · 夜天光","茉莉安 · 霄鹰","辰星 · 琼弦","瑟瑞斯 · 悠游","凯茜娅 · 狂诗","胧嫣 · 瑞狐","奈莉德 · 冥河代理人","卜卜 · 小天师"];
 const titles=["镜心呈慕","月下轻影","双重告白","光影瞬息"];
 const films=roles.map((name,i)=>movie(name,titles[i]||"历期招募"));
 const alternates=films.map((m,i)=>{const a=movie(m.label,titles[i]||"历期招募","role",true);m.pair=a;a.pair=m;return a;});
 const scenes=(label,names)=>names.map((name,i)=>({label:name,kind:"scene",variant:"主版本",duration:["0:47","1:21","0:09","2:06"][i%4],
   subtitle:label+"　·　片段 "+(i+1)+"　·　主版本",detail:"声音由本机剧情音效提供。全屏时点画面或按 Esc 恢复。\n仅点播影片，不推进剧情。",action:"播放 CG"}));
 const main=scenes("主线过场",["开场 · 序幕","第 1 章 · 片段 2","开篇 · 第 2 幕","第 3 章 · 片段 4"]);
 const dlc=scenes("活动过场",["暖风拂境 · 01","暖风拂境 · 02","自往昔归还 · 01","自往昔归还 · 02","极夜行动 · 01","祈誓心约 · 02"]);
 const bosses=scenes("首领过场",["海拉 · 降落地","首领 205 · 01","首领 205 · 02","首领 205 · 03"]);
 const editions=dlc.slice(0,4).map(m=>{const v={...m,variant:"另版",subtitle:m.subtitle.replace("主版本","另版")};v.pair=m;m.pair=v;return v;});
 alternates[0].variant="和谐版";alternates[0].subtitle=alternates[0].subtitle.replace("另版","和谐版");
 const mods=[{label:"CG 鉴赏",version:"1.3.0",detail:"管理单机中心与图鉴首页的片库入口，以及卡池自动播放。停用后沿用原卡池展示。",enabled:true},
             {label:"历期速览",version:"1.1.0",detail:"按活动类型浏览本机可用期次。",enabled:true}];
 const groups=manager?[{label:"模组管理",placeholder:"搜索模组名称",rows:mods}]:
   [{label:"角色影片",rows:films},{label:"武器影片",rows:[movie("薪烛明痕","烛火宿缘","weapon"),movie("瑰翼","荆棘之夜","weapon")]},
    {label:"版本对照",rows:alternates},{label:"主线过场",rows:main},{label:"活动过场",rows:dlc},
    {label:"首领过场",rows:bosses},{label:"过场另版",rows:editions}];
 const from=new URLSearchParams(location.search).get("from");
 function returnToSource() {
   if (from==="riki") location.href="index.html?mode=riki";
   else if (from==="center" && history.length>1) history.back();
   else location.href="index.html";
 }
 if(!manager) for(const g of groups) g.placeholder=g.rows[0]?.kind==="scene"?"搜索片名、期号或场景":"搜索角色、武器或卡池名";
 let group=0,query="",index=0,shown=[],sheet,playing=null,visible;
 function draw() {
   const g=groups[group];
   if(manager) for(const m of mods) {
     m.subtitle=(m.enabled?"已启用":"已停用")+"　·　v"+m.version;m.action=m.enabled?"停用模组":"启用模组";
   }
   const key=s=>s.replace(/[\s·-]/g,"").toLowerCase();
   shown=g.rows.filter(m=>key(m.label+" "+m.subtitle+" "+(m.keywords||"")).includes(key(query)));
   const page=Math.floor(index/12);visible=shown.slice(page*12,page*12+12);
   SoloMovies.list(sheet,g,visible,index%12,shown.length,page,Math.ceil(shown.length/12),manager);
 }
 function load() {
   sheet=SoloMovies.render(root,group,groups,query,manager);
   if(from==="riki") sheet.querySelector(".screen-back span").textContent="返回图鉴";
   sheet.querySelector("input").oninput=ev=>{query=ev.target.value;index=0;draw()};
   draw();
 }
 function play(m) { playing=m;SoloMovies.player(sheet,m,index,shown.length,"播放中"); }
 function leave() { SoloMovies.fullscreen(sheet,false);playing=null;sheet.querySelector(".film-stage")?.remove();draw();sheet.querySelector('[aria-pressed=true][data-film]')?.focus({preventScroll:true}); }
 root.onclick=ev=>{
   const b=ev.target.closest("button");if(!b)return;
   const d=b.dataset, act=d.action;
   if(playing) {
     if(act==="fullscreen"||act==="restore")SoloMovies.fullscreen(sheet,act==="fullscreen");
     else if(act==="leave")leave();
     else if(act==="exit") returnToSource();
     else if(act==="alt")play(playing.pair);
     else if(act==="restart")play(playing);
     else if(act==="following"||act==="previous"){index=(index+(act==="following"?1:-1)+shown.length)%shown.length;play(shown[index]);}
     return;
   }
   if(d.filmGroup!=null){group=+d.filmGroup;index=0;query="";load();return;}
   if(d.film!=null)index=Math.floor(index/12)*12+(+d.film);
   else if(act==="next"||act==="prev")index=(Math.floor(index/12)+(act==="next"?1:-1))*12;
   else if(act==="clear"){query="";index=0;sheet.querySelector("input").value="";}
   else if(act==="close"||act==="back")returnToSource();
   else if(act==="confirm"&&shown[index]) {
     if(!manager){play(shown[index]);return}
     shown[index].enabled=!shown[index].enabled;
   } else if(act==="info") {
     const item=shown[index];const dlg=document.querySelector("dialog");
     dlg.querySelector("h3").textContent=item.label;dlg.querySelector("p").textContent=item.detail;dlg.showModal();return;
   }
   draw();
 };
 document.addEventListener("keydown",ev=>{
   if(ev.key!=="Escape"||document.querySelector("dialog").open)return;
   if(playing && sheet.querySelector(".film-stage.is-wide"))SoloMovies.fullscreen(sheet,false);
   else if(playing) leave();else if(query){query="";index=0;load()}else returnToSource();
 });
 root.insertAdjacentHTML("afterend",'<dialog><section><h3></h3><p></p><form method="dialog"><button>返回</button></form></section></dialog>');
 load();
})();
