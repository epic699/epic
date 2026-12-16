using System;
using System.IO;
using System.Linq;
using UnityEngine;
using static FactorySchedule;

// Read-only evidence and explanations. Keep executed decisions separate from changing previews.
public sealed partial class FactorySchedulePanel
{
    [Serializable] class Evidence { public int seed=0; public double improvement=0,score=0,baseline=0; }
    [Serializable] class Pair { public int seed=0; public string selected=null,baseline=null; public double reference=0,reviewed=0,fixedSW=0; }
    [Serializable] class Summary { public int cases=0; }
    [Serializable] class History { public Summary summary=null; public Pair[] rows=null; }
    [Serializable] class RunRecord
    {
        public string rule=null,finalRule=null;
        public double predicted=0,deliverySeconds=0;
        public int delivered=0,operations=0,reviews=0;
        public bool finished=false,adaptive=false;
    }
    static readonly string[] RunFiles={"edd","edd-2","edd-3","adaptive","adaptive-2","adaptive-3","edd-stress","spt-stress","adaptive-stress"};
    static readonly string[] Views={"现场复评","规则库","历史回放","三维复跑","术语速查","排产图"};
    int view,listPage,evidenceIndex;
    string picked;
    bool showDecision;
    Knowledge archive;
    History history;
    RunRecord[] runs;
    string readError;

    static History ReadHistory()
    {
        string path=ReportPath("review-paired.json");
        if(Application.isEditor && !File.Exists(path))path=Path.Combine("Documentation","SeEvo-replay.json");
        var h=JsonUtility.FromJson<History>(File.ReadAllText(path));
        if(h?.summary==null || h.rows==null || h.rows.Length==0 || h.rows.Length!=h.summary.cases ||
            h.rows.Any(r=>r==null || r.reference<=0 || r.reviewed<=0 || r.fixedSW<=0 || string.IsNullOrEmpty(r.selected)))
            throw new InvalidDataException("回放明细缺失或与汇总不符");
        return h;
    }
    public static int ArchivedReplayCount()=>ReadHistory().rows.Length;
    void LoadView()
    {
        readError=null;
        try
        {
            if(view==1 && archive==null)
            {
                var a=JsonUtility.FromJson<Knowledge>(File.ReadAllText(ReportPath("knowledge.json")));
                if(a?.library==null || a.library.Length==0 || a.library.Any(e=>e?.rule==null))
                    throw new InvalidDataException("规则库为空或缺少规则");
                archive=a;
            }
            if(view==2 && history==null)history=ReadHistory();
            if(view==3 && runs==null)
            {
                runs=RunFiles.Select(id=>{
                    string name="rerun-"+id+".json";
                    string path=Application.isEditor?Path.Combine("Documentation","Preliminary","附录_运行记录",name):ReportPath(name);
                    var r=JsonUtility.FromJson<RunRecord>(File.ReadAllText(path));
                    if(r==null || !r.finished || r.deliverySeconds<=0)throw new InvalidDataException(name+" 没有完成记录");
                    return r;
                }).ToArray();
            }
        }
        catch(Exception e){readError=e.Message;}
    }
    void Pager(int count,int size)
    {
        int pages=Math.Max(1,(count+size-1)/size);
        listPage=Mathf.Clamp(listPage,0,pages-1);
        GUI.enabled=listPage>0;
        if(Button(713,130,99,"上一页")){listPage--;picked=null;}
        GUI.enabled=listPage<pages-1;
        if(Button(958,130,102,"下一页")){listPage++;picked=null;}
        GUI.enabled=true;
        Label(830,131,124,$"第 {listPage+1} / {pages} 页");
    }
    void Note(int y,string text,bool muted=false,int size=17)
    {
        var style=FactoryGUI.Text(font,size,muted);
        style.wordWrap=true;
        style.alignment=TextAnchor.UpperLeft;
        GUI.Label(new Rect(1138,y,365,78),text,style);
    }
    static string BaseName(string id)=>id switch {
        "SPT-v1"=>"短工时优先","EDD-v1"=>"最早交期优先","MOR-v1"=>"剩余工序最多优先",
        "急单优先-v1"=>"急单优先",_=>id
    };
    static string BaseExample(string id)=>id switch {
        "SPT-v1"=>"Shortest Processing Time · 例如需要 60 秒与 90 秒，先做 60 秒的工件。",
        "EDD-v1"=>"Earliest Due Date · 例如 10 分钟和 60 分钟后到期，先做前者。",
        "MOR-v1"=>"Most Operations Remaining · 例如还剩两道和一道工序，先做两道的工件。",
        "急单优先-v1"=>"例如普通单先到，急单后到。两件均可派工时，先做急单。",_=>""
    };
    static string Meaning(Rule r)
    {
        if(string.IsNullOrEmpty(r.program))return BaseName(r.name);
        try{r.Validate();}catch(ArgumentException){return "表达式无效，跳过这条规则";}
        string s=r.Explain();
        return s.Substring(s.IndexOf("    ",StringComparison.Ordinal)+4);
    }
    static string Example(Rule r)
    {
        if(string.IsNullOrEmpty(r.program))return BaseExample(r.name);
        try{r.Validate();}catch(ArgumentException){return "请检查归档表达式";}
        var op=new Operation{options=new[]{new Option{seconds=300},new Option{seconds=360}}};
        var j=new Job{route=new[]{op,op},urgent=true,arrival=0,due=5400};
        string example=r.program.EndsWith(":F")?"选用时短的机床":r.program.EndsWith(":L")?"选累计负载低的机床":"选负载加用时较低的机床";
        return $"例 · 急单剩两道，均可选 300 或 360 秒。已等半小时，距交期一小时，无搬运。得分 {r.Priority(j,0,300,1800,false):0.###}，{example}。";
    }
    void Guide(FactoryProductionLine line,FactoryRouteDemo demo,bool canStart)
    {
        for(int i=0;i<Views.Length;i++)
        {
            GUI.enabled=i!=5 || plans.Count>0 && input.jobs.Length>0;
            if(Button(26+174*i,78,164,Views[i],i==view)){
                view=i;listPage=evidenceIndex=0;picked=readError=message=null;
                if(i==5){detail=0;view=0;barIndex=0;return;}
            }
        }
        GUI.enabled=true;
        if(readError==null)LoadView();
        if(readError!=null)
        {
            Label(26,195,1036,"暂时无法读取归档 · "+readError);
            Label(26,245,1036,"检查随程序提供的调度文件，补齐后点「刷新预览」。仍可返回「现场复评」查看可用方案。");
        }
        else if(view==0)ReviewList(line,demo,canStart);
        else if(view==1)LibraryList();
        else if(view==2)ReplayList();
        else if(view==3)RunList();
        else Glossary();
        string tip=view==0?"点规则名看中文算例。切换预览只改变计算范围。选「排产图」可查看逐件派工。":
            "只读 · 不改变订单和机床。点「现场复评」回到本轮，点「术语速查」查字母。";
        Label(26,665,1038,!string.IsNullOrEmpty(GUI.tooltip)?GUI.tooltip:message??tip,true);
    }
    void ReviewList(FactoryProductionLine line,FactoryRouteDemo demo,bool canStart)
    {
        bool past=demo && demo.LastReview!=null && (review==null || showDecision);
        var data=past?demo.LastReview:review;
        if(data==null)
        {
            Label(26,165,1032,input.jobs.Length==0?"没有待派工件":"暂时无法完成预测",false,23);
            Label(26,230,1032,line.Finished?"本轮已结束。可导出运行记录，或重新开始。":
                input.jobs.Length>0?message??"检查机床状态后刷新预览。":line.Running?"已派工的工件继续流转。去「订单派工」查看单件进度。":"请到「订单派工」录入新订单。");
            Note(110,"无待排方案时仍可查阅「规则库」「历史回放」与「三维复跑」。");
            return;
        }
        var rows=data.BaselinePlans.Concat(data.Candidates).ToArray();
        string scope=past?"上次决策留档 · 非当前预测":input.liveRoute?"全线预测 · 含物流":"人工预测 · 不含全线物流";
        Label(26,130,680,$"{scope}    人工基线 {data.BaselinePlans.Count} 条 · 候选 {data.Candidates.Count} 条 · 未通过 {data.Rejected} 条");
        Pager(rows.Length,8);
        Label(26,177,180,"规则 · 点击查看",true);
        Label(222,177,304,"中文含义",true);
        Label(539,177,152,"预计完工",true);
        Label(700,177,182,"较最佳基线节省",true);
        Label(890,177,170,"首台机床",true);
        int y=214;
        foreach(var p in rows.Skip(8*listPage).Take(8))
        {
            bool valid=p.waiting.Length==0 && p.bars.Count>0;
            if(Button(26,y,180,p.rule.name,picked==p.rule.name))picked=p.rule.name;
            Label(222,y,304,Meaning(p.rule),true,16);
            Label(539,y,152,valid?$"{p.makespan:F1} 秒":"未排完");
            Label(700,y,182,valid && data.Baseline!=null?$"{data.Baseline.makespan-p.makespan:+0.0;-0.0;0.0} 秒":"—");
            Label(890,y,170,valid?$"CNC {p.bars[0].machine:D2}"+(p==data.Winner?" · 推荐":""):"等待");
            y+=48;
        }
        Label(26,607,1036,past?"上表是最近一次自动复评的计算结果，区别于随现场更新的预览。交付实绩请看底栏。":
            pool==null || pool.Length==0?"规则库不可用。仅比较人工基线，请检查 knowledge.json 后刷新。":
            "候选按库顺序取最多 20 条有效规则，按完工时间排序。负数表示更慢。预测每 2 秒更新。",true);
        Note(74,past?$"执行依据 · 第 {demo.ReviewCount} 次自动复评":line.Running?"正在执行 · "+(line.Dispatch.ActiveRule?.name??"人工分配"):line.Dispatch.ActiveRule==null?"待机 · 只预览，尚未派工":"待机 · 已选 "+line.Dispatch.ActiveRule.name,true);
        Note(125,data.Winner==null?"没有完整方案":$"推荐  {data.Winner.rule.name}   {data.Winner.makespan:F1} 秒",false,21);
        Note(182,data.Baseline==null?"人工基线未排完。检查停用机床。":$"最佳人工基线 {data.Baseline.rule.name}，预计 {data.Baseline.makespan:F1} 秒。候选须快过基线 0.001 秒以上才替换。");
        var focus=rows.FirstOrDefault(r=>r.rule.name==picked)??data.Winner??rows[0];
        Note(277,"查看  "+focus.rule.name+"  ·  "+focus.rule.source,true);
        Note(318,Meaning(focus.rule));
        Note(395,Example(focus.rule));
        if(demo && demo.LastReview!=null && review!=null && line.RouteMode)
        {
            if(Button(1138,626,364,past?"返回当前预测":"查看最近一次执行依据"))
            {showDecision=!past;listPage=0;picked=null;}
        }
        Note(500,past?(review==null?"当前待排为零或无法排产。去「订单派工」查状态。":"这是复评时的预计完工时间。新预测不会自动替换正在执行的规则。"):line.RouteMode?
            (demo && demo.Adaptive?"自动复评中，插单或停机后查看执行规则。":"固定规则运行，预览不会切换规则。"):
            !input.liveRoute?"切换到全线预览后才能自动执行。手动已装夹时需重新开始。":"执行将重新计算并启动运输。请看底栏交付数。");
        if(canStart)
        {
            GUI.enabled=!past && input.liveRoute && data.Winner!=null && !line.Paused && line.ControlError==null;
            if(Button(1138,635,364,"自动复评并执行",true))
            {
                demo.StartDemo(null,pool);
                if(demo.Busy){line.GetComponent<DirectFactoryControls>()?.ShowMonitor(false);refreshAt=0;}
                else message=demo.Status;
            }
            GUI.enabled=true;
        }
    }

    void LibraryList()
    {
        var entries=archive.library;
        Label(26,130,675,$"前期归档 · {entries.Length} 条规则，点名称查证据。复评不调用模型。");
        Pager(entries.Length,9);
        Label(26,174,185,"规则名",true);Label(215,174,440,"中文含义 · 同类任务优先高分",true);
        Label(672,174,170,"来源",true);Label(842,174,225,"证据数 / 历史最大降幅",true);
        var visible=entries.Skip(listPage*9).Take(9).ToArray();
        int y=211;
        foreach(var e in visible)
        {
            if(Button(26,y,174,e.rule.name,picked==e.rule.name)){picked=e.rule.name;evidenceIndex=0;}
            Label(215,y,450,Meaning(e.rule),false,16);
            Label(672,y,166,e.rule.source,true);
            Label(842,y,215,e.evidence?.Length>0?$"{e.evidence.Length} 组   /   {e.bestGain:P2}":"缺少证据");
            y+=47;
        }
        var chosen=visible.FirstOrDefault(e=>e.rule.name==picked)??visible[0];
        Note(80,chosen.rule.name+"  ·  "+chosen.rule.source,false,20);
        Note(131,Meaning(chosen.rule));
        Note(210,Example(chosen.rule));
        Note(310,"历史最大降幅取自 bestGain，只反映归档样例，不能预测当前订单。",true);
        var records=chosen.evidence;
        if(records==null || records.Length==0){Note(410,"缺少证据，检查 knowledge.json。");return;}
        int i=evidenceIndex%records.Length;
        var ev=records[i];
        if(ev!=null)
        {
            Note(407,$"证据 {i+1} / {records.Length}   ·   种子 {ev.seed}");
            Note(465,$"基准 {ev.baseline:0.##} 秒 → 规则 {ev.score:0.##} 秒。归档降幅 {ev.improvement:P2}。");
        }
        if(Button(1138,570,364,"下一组证据"))evidenceIndex=(i+1)%records.Length;
        Label(26,625,1032,"K 是规则库前缀。可在「术语速查」查公式。完整归档中的规则未必都进入本次复评。",true);
    }
    void ReplayList()
    {
        var rows=history.rows;
        Label(26,130,675,$"归档 · {rows.Length} 组合成订单 · 同组使用相同停机与工时扰动");
        Pager(rows.Length,10);
        int[] x={26,132,316,516,685,858};
        string[] head={"种子","选中基线","复评选择","基线秒","复评秒","固定 S*W:F 秒"};
        for(int k=0;k<x.Length;k++)Label(x[k],177,183,head[k],true);
        int y=213;
        foreach(var r in rows.Skip(listPage*10).Take(10))
        {
            string[] row={r.seed.ToString(),r.baseline,r.selected,r.reference.ToString("0.##"),r.reviewed.ToString("0.##"),r.fixedSW.ToString("0.##")};
            for(int k=0;k<x.Length;k++)Label(x[k],y,178,row[k]);
            y+=40;
        }
        void Compare(int top,string title,Func<Pair,double> value)
        {
            int wins=rows.Count(r=>value(r)>r.reviewed),ties=rows.Count(r=>value(r)==r.reviewed);
            double gain=1-rows.Sum(r=>r.reviewed)/rows.Sum(value);
            Note(top,title+" · 复评胜 / 平 / 负",true);
            Note(top+44,$"{wins} / {ties} / {rows.Length-wins-ties}   ·   用时缩短 {gain:P3}");
        }
        Compare(90,"对比最佳预测基线",r=>r.reference);
        Compare(215,"对比固定组合规则",r=>r.fixedSW);
        Note(352,"用时缩短 = 1 − 复评总秒数 / 对照总秒数。负数表示复评较慢。");
        Note(451,"固定 S*W:F 将短工时分乘剩余工时。例 · 300 秒且剩 1 小时，得 10 分，选用时短的机床。");
        Note(552,"合成回放不含车间物流。要看末件上架，请选「三维复跑」。",true);
        Label(26,618,1036,"种子是可重复生成订单的编号。先按额定工时选规则，再加入扰动回放。用时越短越好。",true);
    }
    void RunList()
    {
        Label(26,132,1032,"归档 · 2026-12-16 三维仿真 · 时间为仿真秒，按末件上架计交付");
        int[] x={26,174,350,536,688,810,925};
        string[] head={"工况","启动规则","结束规则","件 / 工序","复评次数","启动预测","交付用时"};
        for(int k=0;k<x.Length;k++)Label(x[k],182,145,head[k],true);
        for(int i=0;i<runs.Length;i++)
        {
            var r=runs[i];
            string[] row={(RunFiles[i].EndsWith("stress")?"扰动":"普通")+(r.adaptive?" · 自动":" · 固定"),r.rule,r.finalRule,
                r.delivered+" / "+r.operations,r.reviews.ToString(),r.predicted.ToString("F2"),r.deliverySeconds.ToString("F2")};
            for(int k=0;k<x.Length;k++)Label(x[k],225+43*i,145,row[k]);
        }
        Note(92,"固定沿用同一规则。自动会在特定事件后重新比较，结果可能不变。");
        Note(206,"普通轮与扰动轮的件数不同，只比较相同工况。启动预测没有提前加入后续插单。");
        Note(345,"交付用时来自归档仿真。它不代表现实工厂的生产时间，也不代表本轮结果。");
        Note(476,"本轮请看底栏「交付」。点「导出运行记录」保存当前进度。",true);
        Label(26,624,1036,"每行对应一次独立复跑。规则中文释义见「规则库」和「现场复评」。",true);
    }
    void Glossary()
    {
        string[] lines={
            "派工就是决定谁先做、哪台做。基线是人工写的参照规则。候选是参与比较的备选规则。",
            "SPT-v1 短工时优先 · 60 秒先于 90 秒。EDD-v1 最早交期优先 · 10 分钟后到期先于 60 分钟。",
            "MOR-v1 剩余工序最多优先 · 剩两道先于一道。急单优先-v1 · 急单先于普通单。v1 表示版本。",
            "例 · K-N+S:F 先看分数。剩 2 道、当前用时 300 秒时，N + S = 2 + 10 = 12，再选用时短的机床。",
            "N 剩余工序数    S 短工时分 = 3600 / (60 + 用时秒)    D 长工时分 = 用时秒 / 1800",
            "W 各剩余工序最短加工小时之和    A 订单等待小时    U 急单为 4，普通为 0",
            "T 交期紧迫分 = 24 / max(1, 1 + 距交期小时)    F 机床稀缺分 = 4 / 本工序机床选项数",
            "从左向右计算，* 是乘，/ 是除以 (1 + 右值)。例 · S/U 中 S 为 10、急单 U 为 4，得 2。",
            "冒号后看机床 · F 用时短，L 累计负载低，B 负载加用时低。用时含适用的搬运与接力。",
            "例 · 两台机床用时 60、90 秒，负载 100、0 秒。F 选前者，L 和 B 都选后者。",
            "复评用相同待排清单比较预计完工秒数。全线先排无需再备料的工序，同类先看高分，再看到达时间和编号。"};
        for(int i=0;i<lines.Length;i++)Label(26,138+i*45,1038,lines[i],i%2==1,17);
        Note(90,"CNC · 计算机数控机床。CNC 01 是现场编号为 01 的机床。");
        Note(190,"MO-001-03 是记录里的生产订单号和件号，对应「订单 1 · 第 3 件」。FG 是成品架位号前缀。");
        Note(295,"在制指已经进入流程但还没交付。领取后还要上架，交付数才增加。");
        Note(400,"s 表示秒。加工利用率看加工占用时间。候选权重是同机评分的相对值，不是成功概率。");
        Note(515,"Qwen2.5:7B 是前期生成规则的模型名。现场比较已有规则，不调用模型。",true);
    }
}
