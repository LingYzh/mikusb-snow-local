/* 和游戏目录共用的片库、播放器控制条与模组管理组件。演示画面不读取本机影片。 */
const SoloMovies = (() => {
  const {escape: e,icon}=SoloUI, {action} = SoloScreen;
  const render = (root, group, groups, query, management=false) => {
    root.innerHTML = SoloScreen.layout(management ? "模组" : "CG 鉴赏",()=>groups[group],query);
    const sheet=root.querySelector(".solo-screen");
    sheet.classList.add("film-library");
    if(management) sheet.classList.add("film-management");
    sheet.querySelector(".screen-groups").innerHTML=groups.map((g,i)=>
      '<button data-film-group="'+i+'" aria-pressed="'+(i===group)+'"><span>'+e(g.label)+'</span></button>').join("");
    sheet.querySelector(".screen-back span").textContent="返回上一级";
    sheet.querySelector(".screen-tools").innerHTML=action("清空","clear",!!query);
    return sheet;
  };
  function thumbnail(m) {
    if(m.kind==="scene") return '<span class="film-duration" aria-label="时长"><small>'+e(m.duration)+'</small></span>';
    const picture = /^data:image\/webp;base64,[A-Za-z0-9+/]+=*$/.test(m.thumbnail||"")
      ? '<img alt="" draggable="false" src="'+e(m.thumbnail)+'">'
      : icon(m.kind==="weapon"?"recruit":"seasons");
    return '<span class="film-icon'+(m.kind==="weapon"?" is-weapon":"")+'" aria-hidden="true">'+picture+'</span>';
  }
  function list(sheet,group,visible,focus,total,page,count,management) {
    sheet.querySelector(".screen-head h2 span").textContent=group.label;
    sheet.querySelector(".screen-count").textContent=total+(management?" 项":" 部");
    sheet.querySelector(".screen-tools button").disabled=!sheet.querySelector("input").value;
    sheet.querySelector(".screen-pager").innerHTML=count>1?
      (page>0?action("上一页","prev"):"")+"<b>"+(page+1)+" / "+count+"</b>"+(page+1<count?action("下一页","next"):""):"";
    sheet.querySelector(".screen-results").innerHTML=visible.map((m,i)=>
      '<button class="screen-result'+(m.kind==="scene"?" is-scene":"")+'" data-film="'+i+'" aria-pressed="'+(i===focus)+'">'+
      (management?"":thumbnail(m))+
      "<b>"+e(m.label)+"</b></button>").join("");
    const m=visible[focus];
    sheet.querySelector(".screen-summary").innerHTML=m?
      "<h3>"+e(m.label)+"</h3><p>"+e(m.subtitle)+'</p><p class="screen-condition">'+e((m.detail||"").split("\n",1)[0])+
      '</p><div class="screen-actions">'+action("详情","info")+action(m.action,"confirm")+"</div>":
      "<h3>没有匹配的结果</h3><p>清空搜索，或换个关键词再试。</p>";
  }
  function player(sheet,m,index,count,state) {
    sheet.querySelector(".film-stage")?.remove();
    sheet.insertAdjacentHTML("beforeend",'<section class="film-stage" role="dialog" aria-modal="true" aria-label="影片播放"><header>'+
      action("‹ 返回片库","leave")+"<h3>"+e(m.label)+"　·　"+e(m.variant)+"</h3><b>"+(index+1)+" / "+count+"</b>"+
      action("全屏","fullscreen")+action("×","exit")+"</header><figure><strong>"+e(m.subtitle)+"</strong><small>播放器画面示意</small></figure><footer>"+
      (count>1?action("上一部","previous")+action("下一部","following"):"")+
      "<b>"+e(state)+"</b>"+(m.pair?action(m.variant==="主版本"?(m.pair.variant==="和谐版"?"切换至和谐版":"切换至另版"):"切换至主版","alt"):"")+
      action("重新播放","restart")+'</footer><button class="film-return" data-action="restore" aria-label="退出全屏"><span>点击画面或按 Esc 退出全屏</span></button></section>');
    sheet.querySelector('[data-action="leave"]').focus({preventScroll:true});
  }
  // The same surface stays mounted. Only the video bounds and controls change.
  function fullscreen(sheet,on) {
    const stage=sheet.querySelector(".film-stage");
    if(!stage)return;
    stage.classList.toggle("is-wide",on);
    document.documentElement.classList.toggle("cinema-mode",on);
    stage.querySelector(on?".film-return":'[data-action="fullscreen"]').focus({preventScroll:true});
  }
  return {render,list,player,fullscreen};
})();
