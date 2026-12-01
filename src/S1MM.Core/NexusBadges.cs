using System.Text.Json;

namespace S1MM.Core;

/// <summary>
/// Script for the built-in Nexus browser. Nexus puts a "Downloaded" badge on a mod tile when the account ever
/// downloaded the mod, even if it was long ago or through another manager. This hides that badge on tiles of mods
/// that aren't installed, so the Browse tab agrees with the Mods tab.
/// </summary>
public static class NexusBadges
{
    private const string Template = """
        (function(){try{
        var IDS = /*IDS*/[];
        if(window.__s1mmBadge){window.__s1mmBadge.ids=IDS;if(window.__s1mmBadge.run)window.__s1mmBadge.run();return;}
        var st=window.__s1mmBadge={ids:IDS,run:null};
        function modId(tile){
          var a=tile.querySelector('a[href*="/mods/"]');
          var m=a&&/\/mods\/(\d+)/.exec(a.getAttribute('href')||'');
          return m?parseInt(m[1],10):0;
        }
        function labelOf(el){
          var l=(el.getAttribute('aria-label')||el.getAttribute('title')||'');
          var n=el.querySelector('[aria-label],[title]');
          if(!l&&n)l=n.getAttribute('aria-label')||n.getAttribute('title')||'';
          return l;
        }
        // the small overlay in the top-left corner of a tile's picture: not the picture, not the options button
        function findBadge(tile){
          var wrap=tile.querySelector('.relative')||tile.firstElementChild; if(!wrap)return null;
          var wr=wrap.getBoundingClientRect(); if(wr.width===0)return null;
          var all=wrap.querySelectorAll('*'),found=[];
          for(var i=0;i<all.length;i++){
            var el=all[i];
            if(el.tagName==='IMG'||el.tagName==='A'||el.tagName==='svg'||el.tagName==='path')continue;
            if(el.closest('[aria-label="Mod options"],[role="menu"]'))continue;
            if(getComputedStyle(el).position!=='absolute')continue;
            var r=el.getBoundingClientRect();
            if(r.width<8||r.width>64||r.height<8||r.height>64)continue;
            if(r.left-wr.left>56||r.top-wr.top>56)continue;
            var lab=labelOf(el); if(lab&&!/download/i.test(lab))continue;
            found.push(el);
          }
          for(var j=0;j<found.length;j++){
            var inner=false;
            for(var k=0;k<found.length;k++)if(k!==j&&found[k].contains(found[j])){inner=true;break;}
            if(!inner)return found[j];
          }
          return null;
        }
        function run(){
          var tiles=document.querySelectorAll('[data-e2eid="mod-tile"]');
          for(var i=0;i<tiles.length;i++){
            var tile=tiles[i],id=modId(tile);
            if(!id)continue;
            var installed=st.ids.indexOf(id)>=0;
            var hid=tile.querySelector('[data-s1mm-hid]');
            if(installed){ if(hid){hid.style.removeProperty('display');hid.removeAttribute('data-s1mm-hid');} continue; }
            if(hid)continue;
            var b=findBadge(tile);
            if(b){b.style.setProperty('display','none','important');b.setAttribute('data-s1mm-hid','1');}
          }
        }
        st.run=run;
        var t=0;
        function sched(){if(t)return;t=setTimeout(function(){t=0;try{run();}catch(e){}},250);}
        function start(){
          new MutationObserver(sched).observe(document.documentElement,{childList:true,subtree:true});
          run();
        }
        if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',start);else start();
        }catch(e){}})();
        """;

    /// <summary>The script, told which Nexus mod ids are installed.</summary>
    public static string Script(IEnumerable<int> installedModIds) =>
        Template.Replace("/*IDS*/[]", JsonSerializer.Serialize(installedModIds.Distinct().OrderBy(i => i)));
}
