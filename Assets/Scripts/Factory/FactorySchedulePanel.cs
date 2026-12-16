using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using static FactorySchedule;

public sealed class FactorySchedulePanel
{
    [Serializable] class Candidate { public string program=null; public double score=0; public bool valid=false; }
    [Serializable] class Stage
    {
        public string stage=null,reflection=null;
        public int calls=0;
        public double elapsed=0;
        public Candidate[] candidates=null;
    }
    [Serializable] class Entry { public Rule rule=null; }
    [Serializable] class Study
    {
        public Rule elite=null;
        public Entry[] library=null;
        public double[] curve=null;
        public int size=0,calls=0;
        public bool completed=false;
        public double baseline=0,validRate=0,within60=0,elapsed=0;
        public Stage[] history=null;
        public int[] alerts=null;
    }
    System.Diagnostics.Process worker;
    bool online,discovery=true;
    bool ModelStart=>discovery && File.Exists(ReportPath("discover.json"));
    int generation;
    void StartEvolution()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder,"request.json"),JsonUtility.ToJson(input,true));
            worker=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                FileName="python",WorkingDirectory=Directory.GetCurrentDirectory(),
                Arguments="-X utf8 Tools/Scheduling/study.py online ValidationReports/Scheduling/request.json 1 --local"+(ModelStart?" --discover":""),
                UseShellExecute=false,CreateNoWindow=true});
            message="SeEvo 正在评测现场快照，原派工规则继续运行";
        }
        catch(Exception e){message="请检查 Python 是否在 PATH，保留当前派工 · "+e.Message;}
    }
    [Serializable] class Scores { public double GP=0,GEP=0,SeEvo=0,fourBaseline=0; }
    [Serializable] class Trial { public int seed=0; public Scores scores=null; }
    [Serializable] class Research { public Trial[] cases=null; }
    [Serializable] class Knowledge { public int size=0; public Entry[] library=null; }
    public static Rule[] ArchivedRules()
    {
        try
        {
            var path=ReportPath("knowledge.json");
            if(!File.Exists(path))return Array.Empty<Rule>();
            var data=JsonUtility.FromJson<Knowledge>(File.ReadAllText(path));
            return data?.library?.Select(e=>e?.rule).ToArray()??Array.Empty<Rule>();
        }
        catch(Exception e){Debug.LogWarning("读取 SeEvo 规则库失败 · "+e.Message);return Array.Empty<Rule>();}
    }
    Review review;
    Rule[] pool;
    int reviewPage;
    [Serializable] class ReplayScore { public int wins=0,ties=0,losses=0; public double savedPercent=0; }
    [Serializable] class ReplaySummary { public int cases=0; public ReplayScore reference=null,fixedSW=null; }
    [Serializable] class ReplayFile { public ReplaySummary summary=null; }
    ReplaySummary replay;
    static ReplaySummary ReadReplay()
    {
        var path=ReportPath("review-paired.json");
        if(!File.Exists(path) && Application.isEditor)path=Path.Combine("Documentation","SeEvo-replay.json");
        var summary=JsonUtility.FromJson<ReplayFile>(File.ReadAllText(path))?.summary;
        if(summary?.reference==null || summary.fixedSW==null || summary.cases<1)
            throw new InvalidDataException("回放报告不完整");
        return summary;
    }
    public static int ArchivedReplayCount()=>ReadReplay().cases;
    void ReplayTable()
    {
        Label(26,184,810,$"历史回放    /    {replay.cases} 组合成订单    /    隐藏故障与工时偏差后选规则",false,20);
        if(Button(852,182,208,"返回当前订单"))replay=null;
        if(replay==null)return;
        Label(26,258,280,"对照策略",true);
        Label(330,258,320,"复评胜   /   平   /   负",true);
        Label(700,258,360,"累计完工时间缩短",true);
        void Row(int y,string text,ReplayScore result)
        {
            FactoryGUI.Fill(new Rect(26,y-14,1032,1),new Color(.22f,.27f,.29f));
            Label(26,y,300,text);
            Label(330,y,320,$"{result.wins}      /      {result.ties}      /      {result.losses}");
            Label(700,y,345,$"{result.savedPercent:+0.000;-0.000;0.000} %",false,20);
        }
        Row(325,"按预测择优的四条基线",replay.reference);
        Row(406,"固定组合规则 S*W:F",replay.fixedSW);
        Label(26,505,1032,"两组用同一批订单回放。选规则时只用额定工时，回放时加入相同的停机和工时变化。");
        Label(26,556,1032,"负数表示复评方案用时更长。合成算例没有车间搬运，不能由此推断三维产线提速。",true);
        Label(26,607,1032,"当前订单的推荐仍在右侧。历史回放不会修改订单、设备或派工。",true);
    }
    void ReviewTable()
    {
        int count=review.Candidates.Count, pages=Math.Max(1,(count+5)/6);
        reviewPage=Math.Min(reviewPage,pages-1);
        if(replay==null)
        {
            if(Button(702,182,150,"历史回放"))
            {
                try
                {
                    replay=ReadReplay();
                }
                catch(Exception e){message="历史回放暂不可用 · "+e.Message;}
            }
            Label(26,184,662,$"现场复评    /    4 条基线     {count} 条有效候选     {review.Rejected} 条未通过",false,21);
            if(pages>1 && Button(864,182,194,$"下一页    {reviewPage+1} / {pages}"))reviewPage=(reviewPage+1)%pages;
            int[] xs={26,270,472,634,816};
            string[] heads={"规则与表达式","来源","预计完工","比最佳基线节省","首道派工"};
            for(int i=0;i<xs.Length;i++)Label(xs[i],236,180,heads[i],true);
            int y=284;
            foreach(var plan in review.Candidates.Skip(6*reviewPage).Take(6))
            {
                var first=plan.bars[0];
                FactoryGUI.Fill(new Rect(26,y-7,1032,1),plan==review.Winner?FactoryGUI.Accent:new Color(.22f,.27f,.29f));
                Label(xs[0],y,236,plan.rule.name+"  "+plan.rule.program);
                Label(xs[1],y,194,plan.rule.source,true);
                Label(xs[2],y,155,$"{plan.makespan:F1} s");
                Label(xs[3],y,170,review.Baseline==null?"—":$"{review.Baseline.makespan-plan.makespan:+0.0;-0.0;0.0} s");
                Label(xs[4],y,246,$"{first.job} → CNC {first.machine:D2}");
                y+=52;
            }
            if(count==0)Label(26,290,1020,"无有效候选，可用人工基线继续演示。");
            Label(26,612,1034,review.Winner?.rule.Explain()??"没有可行方案",true);
        }
        else ReplayTable();
        var baseline=review.Baseline;
        Label(1138,338,364,baseline==null?"基线不可用":$"最佳基线   {baseline.rule.name}   {baseline.makespan:F1} s");
        Label(1138,389,364,review.Winner==null?"等待可用机床":review.Winner==baseline?"候选未领先，保留基线":"候选领先，采用新规则",false,19);
        Label(1138,437,364,"推荐    "+review.Winner?.rule.name);
        Label(1138,483,364,"同分优先基线，按预计完工时间比较",true);
        Label(1138,528,364,input.liveRoute?"已计入搬运、接力和装卸预约":"请切换全线预览以计入物流",true);
        Label(1138,573,364,"自动模式遇到插单或停机将重新评估",true,16);
    }
    Research comparison;
    int archiveCount;
    bool comparing;
    void LoadComparison()
    {
        try
        {
            comparison=JsonUtility.FromJson<Research>(File.ReadAllText(ReportPath("evolution-compare.json")));
            archiveCount=JsonUtility.FromJson<Knowledge>(File.ReadAllText(ReportPath("knowledge.json"))).size;
            if(comparison?.cases==null || comparison.cases.Length==0 ||
                comparison.cases.Any(c=>c?.scores==null || c.scores.fourBaseline<=0))
                throw new InvalidDataException("对照数据不完整");
            comparing=true;
            message="合成训练算例，完工时间越短越好。GP 与 GEP 均使用单运算符规则，保留四条基线作为回退。";
        }
        catch(Exception e){message="对照报告未就绪 · "+e.Message;}
    }
    void CompareTable()
    {
        Label(26,184,560,"SeEvo    /    多算例对照",false,23);
        if(Button(848,182,212,"返回进化过程")){comparing=false;message=null;return;}
        int[] columns={26,146,354,526,698,870};
        string[] headings={"算例","四基线最佳","GP","GEP","SeEvo","较基线缩短"};
        for(int i=0;i<headings.Length;i++)Label(columns[i],244,162,headings[i],true);
        int y=300;
        foreach(var c in comparison.cases.Take(5))
        {
            FactoryGUI.Fill(new Rect(26,y-9,1030,1),new Color(.22f,.27f,.29f));
            var v=c.scores;
            Label(columns[0],y,105,$"#{c.seed}");
            var times=new[]{v.fourBaseline,v.GP,v.GEP,v.SeEvo};
            for(int i=0;i<times.Length;i++)
            {
                Label(columns[i+1],y,160,$"{times[i]:0.#} s");
                if(times[i]==times.Min())FactoryGUI.Fill(new Rect(columns[i+1],y+34,96,3),FactoryGUI.Accent);
            }
            Label(columns[5],y,170,$"{1-v.SeEvo/v.fourBaseline:P2}");
            y+=58;
        }
        Label(26,610,1034,"薄荷色线标出本例最短时间（含并列）     /     4 条初始化候选 + 3 代 × 4 条候选",true);
    }
    void CompareSummary()
    {
        var samples=comparison.cases;
        Label(1138,338,364,$"跨算例规则库    {archiveCount} 条",false,20);
        Label(1138,381,364,$"合成训练算例    {samples.Length} 组",true);
        Label(1138,424,364,"各方法每例    16 个候选名额",true);
        var wins=samples.Count(c=>c.scores.SeEvo<=Math.Min(c.scores.GP,c.scores.GEP));
        Label(1138,479,364,$"SeEvo 最短（含并列）   {wins} / {samples.Length}");
        Label(1138,523,364,$"平均缩短    {samples.Average(c=>1-c.scores.SeEvo/c.scores.fourBaseline):P2}");
        Label(1138,576,364,"现场从库中取前 20 条重新评测",true);
    }
    void Training()
    {
        if(comparing){CompareTable();return;}
        Label(26,184,230,online?"SeEvo    /    现场快照":ModelStart?"SeEvo    /    模型初始化":"SeEvo    /    基线训练",false,19);
        if(Button(264,182,124,"算法对照"))LoadComparison();
        GUI.enabled=!online && worker==null;
        if(Button(400,182,178,ModelStart?"切换基线训练":"切换模型初始化"))
        {
            if(File.Exists(ReportPath(ModelStart?"study.json":"discover.json")))
            {discovery=!ModelStart;refreshAt=0;generation=0;}
            else message="未找到对应训练报告";
        }
        GUI.enabled=worker==null;
        if(Button(592,182,136,online?"返回训练":"现场结果"))
        {
            if(online||File.Exists(Path.Combine(Folder,"online.json"))){online=!online;refreshAt=0;generation=0;}
            else message="尚无现场结果，请先运行一轮";
        }
        GUI.enabled=Application.isEditor && worker==null && input.jobs.Length>0;
        if(Button(740,182,320,!Application.isEditor?"生成新规则需使用 Unity 编辑器":
            worker==null?"用当前快照进化一轮":"进化中 · 保持原派工"))StartEvolution();
        GUI.enabled=true;
        if(study?.history==null||study.curve==null||study.curve.Length<2||study.history.Length<3)
        {Label(26,264,960,"尚无可用报告。编辑器可调用本机 Python 与 Ollama 生成候选。",true);return;}
        int count=Math.Min(study.history.Length/3,study.curve.Length-1);
        if(generation<1||generation>count)generation=1;
        if(Button(26,240,96,"上一代"))generation=Math.Max(1,generation-1);
        Label(146,242,136,$"第 {generation} / {count} 代");
        if(Button(278,240,96,"下一代"))generation=Math.Min(count,generation+1);
        Label(404,242,656,$"四基线最佳  {study.baseline:0.#} s      初始  {study.curve[0]:0.#} s      本代最佳  {study.curve[generation]:0.#} s");
        for(int k=0;k<3;k++)
        {
            var row=study.history[(generation-1)*3+k];
            int y=304+k*99;
            FactoryGUI.Fill(new Rect(26,y-9,1034,1),new Color(.22f,.27f,.29f));
            Label(26,y,148,$"0{k+1}   {row.stage}",false,20);
            string scores=string.Join("      ",(row.candidates??Array.Empty<Candidate>()).Select(c=>c.program+"   "+(c.valid?$"{c.score:0.#} s":"无效")));
            Label(185,y,610,scores.Length>0?scores:"未生成有效候选");
            Label(805,y,250,$"{row.calls} 次请求     {row.elapsed:F1} s",true);
            string note=row.reflection??"本阶段未取得反思，详见报告";
            Label(26,y+40,1030,"原因假设   "+(note.Length>48?note.Substring(0,47)+"…":note),true);
        }
        Label(26,610,1030,"得分高者先加工    /    F 最快机床    L 累计负载最低    B 负载与工时之和最低    /    仅通过复评的候选可选",true,16);
    }
    readonly List<Result> plans=new List<Result>();
    int selected,barIndex,page,detail;
    string message;
    Instance input;
    Study study;
    float refreshAt;
    Font font;
    static string Folder=>Path.Combine(Application.isEditor?Directory.GetCurrentDirectory():Application.persistentDataPath,"ValidationReports","Scheduling");
    static string ReportPath(string name)
    {
        if(!Application.isEditor && name!="online.json")
        {
            var bundled=Path.Combine(Application.streamingAssetsPath,"ValidationReports","Scheduling",name);
            if(File.Exists(bundled))return bundled;
        }
        return Path.Combine(Folder,name);
    }

    bool previewRoute;
    public static Instance Snapshot(FactoryProductionLine line,bool preview=false)
    {
        double now=line.Simulation.Now;
        var stations=line.AllStations.OrderBy(m=>m.id).ToArray();
        var demo=FactoryRouteDemo.For(line);
        bool automatic=line.RouteMode || (preview && demo && (!line.Running || demo.CanTakeOver) && !line.Finished && !line.Failed);
        if(automatic && !line.RouteMode)demo.PreparePreview();
        return new Instance{
            seed=line.SimulationSeed,origin=now,liveRoute=automatic,
            machines=stations.Select(m=>new Machine{id=m.id+1,offline=m.HasFault,
                busy=m.State==FactoryStationState.Idle?0:Math.Max(.1,m.processSeconds*(1-Mathf.Clamp01(m.progress)))}).ToArray(),
            jobs=line.Dispatch.Tickets.SelectMany(t=>t.Jobs.Where(j=>j.Editable).Select(j=>new Job{
                id=j.Code,urgent=t.Urgent,arrival=automatic?demo.ReleaseDelay:0,due=t.Arrival+(t.Urgent?600:3600)-now,
                route=Enumerable.Range(j.Material?j.Material.Operation:0,
                    (automatic?FactoryRouteDemo.Steps(j):line.OperationCount(j))-(j.Material?j.Material.Operation:0)).Select(step=>new Operation{
                    options=stations.Where(m=>(automatic?demo.Compatible(j,step,m):line.Compatible(j,step,m))
                    && (!j.Tray || m.PalletError(j.Tray,true)==null)).Select(m=>new Option{
                        machine=m.id+1,seconds=automatic?FactoryRouteDemo.Seconds(j,step,m):m.processSeconds,
                        area=automatic?demo.Area(m):0,setup=automatic?m.SetupSeconds:0,
                        relay=automatic && demo.RequiresRelay(m),
                        handling=automatic?demo.EstimateHandling(m,step):0}).ToArray(),
                    prepare=automatic && !j.Material && step==0, handling=0
                }).ToArray()

            })).ToArray()
        };
    }
    public void Refresh(FactoryProductionLine line)
    {
        refreshAt=Time.unscaledTime+2;
        try{input=Snapshot(line,previewRoute);}
        catch(Exception e) when(previewRoute && !line.RouteMode)
        {
            previewRoute=false;
            message="自动预览不可用，已切回人工 · "+e.Message;
            input=Snapshot(line);
        }
        plans.Clear();review=null;
        if(input.jobs.Length>100){message="超过 100 件，请导出后使用离线评测";return;}
        if(input.jobs.Any(j=>j.route.Any(o=>o.options.Length==0))){message="等待兼容机床或夹具";return;}
        pool=ArchivedRules();
        study=null;
        try
        {
            if(worker!=null && worker.HasExited)
            {
                online=worker.ExitCode==0;
                worker.Dispose();worker=null;generation=0;
                message=online?"现场评测已结束，当前派工保持不变":"进化失败，请检查 Python、.NET SDK 和 Ollama，保留当前派工";
            }
            var file=ReportPath(online?"online.json":ModelStart?"discover.json":"study.json");
            if(!File.Exists(file))message="缺少 "+Path.GetFileName(file)+"，可继续使用人工规则";
            else
            {
                study=JsonUtility.FromJson<Study>(File.ReadAllText(file));
                if(study?.history==null || study.curve==null || study.library==null ||
                    study.history.Any(row=>row==null || row.candidates?.Any(c=>c==null)==true) ||
                    study.curve.Length<2 || study.history.Length<3)
                    throw new InvalidDataException("训练报告缺少代次、规则库或成绩");
                if(study.completed && (!online||(study.within60>=1 && study.elapsed<=60)))
                {
                    if(online)pool=study.library.Select(e=>e?.rule).Concat(pool).ToArray();
                }
                else {study=null;message="报告不完整或已超时，保留原规则";}
            }
        }
        catch(Exception e){study=null;message="研究结果不可用，保留基线 · "+e.Message;}
        review=new Review(input,input.jobs.Length>0?pool:Array.Empty<Rule>());
        plans.AddRange(review.BaselinePlans);
        if(review.Winner!=null && review.Winner!=review.Baseline)plans.Add(review.Winner);
        if(selected>=plans.Count)selected=0;
        if(detail==3 && review.Winner!=null)selected=plans.IndexOf(review.Winner);
    }
    void Label(int x,int y,int w,string s,bool muted=false,int size=17)
    {
        var style=FactoryGUI.Text(font,size,muted);
        style.wordWrap=false;
        style.clipping=TextClipping.Clip;
        if(!string.IsNullOrEmpty(s) && style.CalcSize(new GUIContent(s)).x>w)
        {
            int n=0,hi=s.Length;
            while(hi-n>1)
            {
                int mid=(n+hi)/2;
                if(style.CalcSize(new GUIContent(s.Substring(0,mid)+"…")).x>w)hi=mid;
                else n=mid;
            }
            GUI.Label(new Rect(x,y,w,32),new GUIContent(s.Substring(0,n)+"…",s),style);
        }
        else GUI.Label(new Rect(x,y,w,32),s,style);
    }
    bool Button(int x,int y,int w,string s,bool on=false)
        =>GUI.Button(new Rect(x,y,w,35),s,FactoryGUI.Button(font,16,on));
    public void Draw(FactoryProductionLine line,Font face,float bottom)
    {
        if(Time.unscaledTime>=refreshAt)Refresh(line);
        font=face;
        var old=GUI.matrix;
        FactoryGUI.Columns(bottom,1104);
        try
        {
            Label(26,20,190,"排产预览",false,26);
            Label(202,25,292,$"待派工 {input.jobs.Length} 件     当前  {line.Dispatch.ActiveRule?.name??"人工"}",true,18);
            Label(1138,20,346,"派工详情",false,25);
            if(detail==2 && !comparing && study?.alerts?.Length>0)
                Label(1300,20,215,"连续失败告警  "+study.alerts.Length,true,16);
            var demo=FactoryRouteDemo.For(line);
            bool canStart=demo && !line.Finished && !line.Failed && (!line.Running || demo.CanTakeOver);
            if(canStart)
            {
                if(Button(506,21,138,input.liveRoute?"切换人工预览":"切换全线预览",input.liveRoute))
                {
                    previewRoute=!input.liveRoute;
                    selected=barIndex=page=0;
                    message=null;
                    Refresh(line);
                }
            }
            GUI.enabled=!line.RouteMode;
            if(Button(656,21,130,"恢复人工")){line.Dispatch.Manual();message="已恢复人工排序，保留机床分配";}
            GUI.enabled=true;
            if(Button(797,21,130,"刷新预览"))Refresh(line);
            GUI.enabled=input.jobs.Length>0;
            if(Button(938,21,130,"导出对照"))
            {
                try
                {
                    Directory.CreateDirectory(Folder);
                    File.WriteAllText(Path.Combine(Folder,"live.json"),JsonUtility.ToJson(input,true));
                    if(review!=null)File.WriteAllText(Path.Combine(Folder,"review.json"),JsonUtility.ToJson(review,true));
                    foreach(var r in plans)File.WriteAllText(Path.Combine(Folder,"plan-"+plans.IndexOf(r)+".json"),JsonUtility.ToJson(r,true));
                    message=(review==null?"仅导出快照至 ":"已导出至 ")+Folder;
                }
                catch(Exception e){message=e.Message;}
            }
            GUI.enabled=true;
            string feedback=message??(detail==3 && demo && demo.Enabled?demo.Decision:null);
            Label(26,664,1040,!string.IsNullOrEmpty(GUI.tooltip)?GUI.tooltip:feedback??(detail==3?"现场复评只比较当前待排工件。执行后可用插单或维护测试复评。":detail==2?"训练曲线仅供参考。执行全线使用上方选中的规则，启动后自动返回车间。":"点选工件查看派工详情。联动预测含运输与上架，未计临时故障，普通单交期为 60 分钟，急单为 10 分钟。"),true);
            if(plans.Count==0)return;
            if(detail==3 && demo && demo.Enabled && input.jobs.Length>0)
                Label(1138,55,364,$"执行中    {line.Dispatch.ActiveRule?.name}   ·   已复评 {demo.ReviewCount} 次",true,15);
            if(input.jobs.Length==0)
            {
                Label(26,105,1030,line.Finished && demo && demo.Attempts>0?demo.Status:"暂无待派工件",false,22);
                if(demo && demo.Attempts>0)
                {
                    Label(26,226,1030,demo.Decision,true);
                    Label(26,169,1030,$"完成转运 {demo.CompletedTransfers} / {demo.Attempts}    ·    各盘累计等待推车 {demo.CartWait:F1} s    ·    峰值并行 {line.MaxParallelMachines} 台");
                }
                return;
            }
            for(int i=0;i<plans.Count;i++)
                if(Button(26+i*(1048/plans.Count),82,1048/plans.Count-10,plans[i].rule.name,selected==i)){selected=i;barIndex=page=0;if(detail==3){detail=0;replay=null;}}
            var p=plans[selected];
            Label(26,134,1044,p.waiting.Length>0?"等待可用机床":$"{(input.liveRoute?"全线预约（待排）":"人工加工预计")}  {p.makespan:F1} s       加工利用率  {p.utilization:P1}       仿真时间  {line.Simulation.Now:F1} s       每 2 秒刷新",true,18);
            GUI.enabled=line.ControlError==null && !line.Paused && p.waiting.Length==0 && p.bars.Count>0;
            if(detail==3)GUI.enabled=replay==null && GUI.enabled && input.liveRoute && review.Winner!=null;
            if(canStart && GUI.Button(new Rect(1278,644,224,52),detail==3?"自动复评并执行":"全线执行 "+p.rule.name,FactoryGUI.Button(font,17,true)))
            {
                if(detail==3)demo.StartDemo(null,pool);
                else demo.StartDemo(p.rule);
                if(demo.Busy)
                {
                    message=null;
                    refreshAt=0;
                    line.GetComponent<DirectFactoryControls>()?.ShowMonitor(false);
                    return;
                }
                message=demo.Status;
            }
            GUI.enabled=detail!=2 && line.ControlError==null && !line.Failed && !line.Finished && p.waiting.Length==0 && p.bars.Count>0;
            if(detail<2 && GUI.Button(new Rect(1138,644,canStart?130:364,52),canStart?"仅派工":"应用排产",FactoryGUI.Button(font,18,!canStart)))
            {
                var timer=System.Diagnostics.Stopwatch.StartNew();
                Refresh(line);
                if(selected<plans.Count && plans[selected].rule.Explain()==p.rule.Explain())
                {
                    p=plans[selected];
                    if(line.RouteMode && demo)demo.PinRule();
                    var n=line.Dispatch.Apply(p);
                    message=$"{p.rule.name}  已派 {n} / {input.jobs.Length} 件   本次重排与提交 {timer.Elapsed.TotalMilliseconds:F1} ms   已交接任务保持原状";
                    line.Record("Reschedule",p.rule.name,"Line",message);
                }
                else message="状态已变化，请重新确认规则";
            }
            GUI.enabled=true;
            barIndex=Mathf.Clamp(barIndex,0,Math.Max(0,p.bars.Count-1));
            if(detail==3)ReviewTable();
            else if(detail==2)Training();
            else
            {
                double horizon=Math.Max(1,p.makespan);
                for(int tick=0;tick<=5;tick++)
                {
                    int x=216+tick*168;
                    Label(x-18,183,65,$"{horizon*tick/5:0.#} s",true,15);
                    FactoryGUI.Fill(new Rect(x,216,1,396),new Color(.22f,.27f,.29f));
                }
                foreach(var m in line.AllStations)
                {
                    int y=224+m.id*56;
                    Label(26,y+4,90,m.name,false,18);
                    string state=m.Maintenance?"维护":m.HasFault?"故障":m.State==FactoryStationState.Idle?"空闲":
                        m.State==FactoryStationState.Processing?$"加工 {m.progress:P0}":m.State==FactoryStationState.Ready?"待取":"转运";
                    Label(116,y+4,98,state,true,16);
                    FactoryGUI.Fill(new Rect(216,y,840,40),new Color(.12f,.17f,.19f));
                    if(m.HasFault)FactoryGUI.Fill(new Rect(216,y,6,40),new Color(.96f,.35f,.2f));
                }
                for(int i=0;i<p.bars.Count;i++)
                {
                    var b=p.bars[i];
                    float w=(float)((b.end-b.start)/horizon*840);
                    var rect=new Rect(216+(float)(b.start/horizon*840),224+(b.machine-1)*56,Mathf.Max(1,w-2),40);
                    string caption=w>115?b.job:"";
                    if(input.liveRoute && w<=115 && w>=31)
                        caption=b.job.Substring(b.job.LastIndexOf('-')+1);
                    var cell=FactoryGUI.Button(font,w>60?17:14,i==barIndex);
                    cell.padding=new RectOffset(1,1,0,0);
                    var hint=$"{b.job}  ·  工序 {b.step}  ·  CNC {b.machine:D2}  ·  {b.start:F1} – {b.end:F1} s";
                    if(GUI.Button(rect,new GUIContent(caption,hint),cell))
                    {
                        barIndex=i;page=detail=0;
                        var station=line.AllStations.First(m=>m.id+1==b.machine);
                        var panel=line.GetComponent<FactoryMachinePanel>();
                        if(panel){panel.collapsed=false;panel.selected=Array.IndexOf(panel.Stations,station);}
                        Highlight(station);
                    }
                }
                FactoryGUI.Fill(new Rect(216+(float)Math.Min(1,(line.Simulation.Now-input.origin)/horizon)*840,216,2,396),Color.white);
                string[] meaning={"短工时优先","最早交期优先","剩余工序最多优先","急单优先"};
                string explanation=selected<meaning.Length?meaning[selected]+"    /    同分按到达时间、工件编号排序":p.rule.Explain();
                Label(26,620,1044,detail==1?p.rule.Explain():explanation,true,17);
            }
            if(p.bars.Count==0)
            {
                Label(1138,92,364,p.waiting.Length>0?"暂无可用机床":"暂无待派工件",true);
                return;
            }
            var job=p.bars[barIndex];
            Label(1138,86,364,$"{job.job}    →    CNC {job.machine:D2}",false,21);
            Label(1138,134,364,$"预计工时     {job.plan:F1} s      /     {job.start:F0} – {job.end:F0} s");
            Label(1138,175,364,$"同机候选相对权重     {job.probability:P1}");
            var stationNow=line.AllStations.First(x=>x.id+1==job.machine);
            GUI.enabled=!line.Failed&&!line.Finished&&line.ControlError==null && (stationNow.Maintenance||(!stationNow.HasFault&&stationNow.State==FactoryStationState.Idle&&!stationNow.machine.IsBusy));
            if(Button(1138,219,364,stationNow.name+(stationNow.Maintenance?"  ·  结束维护":"  ·  置为维护")))stationNow.SetMaintenance(!stationNow.Maintenance);
            GUI.enabled=true;
            string[] tabs={"规则对照","候选工件","SeEvo","现场复评"};
            for(int i=0;i<tabs.Length;i++)if(Button(1138+i*93,285,88,tabs[i],detail==i))
            {
                detail=i;message=null;replay=null;reviewPage=0;
                if(i==3 && review.Winner!=null){barIndex=0;selected=plans.IndexOf(review.Winner);}
            }
            if(detail==3)return;
            if(detail==0)
            {
                double max=Math.Max(1,plans.Max(x=>x.makespan));
                for(int i=0;i<plans.Count;i++)
                {
                    var r=plans[i];
                    Label(1138,339+i*57,241,r.rule.name);
                    Label(1400,339+i*57,105,$"{r.makespan:F1} s");
                    FactoryGUI.Fill(new Rect(1138,375+i*57,(float)(364*r.makespan/max),4),FactoryGUI.Accent);
                }
            }
            else if(detail==1)
            {
                if(page*6>=job.candidates.Length)page=0;
                for(int i=0;i<6 && 6*page+i<job.candidates.Length;i++)
                {
                    int k=6*page+i;
                    Label(1138,337+i*38,364,$"{job.candidates[k]}          {job.probabilities[k]:P1}");
                }
                if(Button(1138,583,364,$"候选翻页    {page+1} / {(job.candidates.Length+5)/6}"))page=(page+1)%((job.candidates.Length+5)/6);
            }
            else
            {
                if(Button(1138,650,canStart?130:364,"返回排产预览")){detail=0;comparing=false;message=null;}
                if(comparing){CompareSummary();return;}
                var curve=study?.curve;
                if(curve==null || curve.Length<2){Label(1138,364,364,"尚无训练记录",true);return;}
                Label(1138,337,364,$"最优    {curve[0]:0.#} → {curve.Last():0.#} s");
                Label(1138,376,364,$"规则 {study.size}    请求 {study.calls}    有效 {study.validRate:P0}",true);
                Label(1138,541,364,$"较四基线最佳    {(study.baseline-curve.Last())/Math.Max(1,study.baseline):P2}");
                Label(1138,578,364,$"较初始种群        {(curve[0]-curve.Last())/Math.Max(1,curve[0]):P2}",true);
                double low=curve.Min(),span=Math.Max(1,curve.Max()-low);
                for(int i=1;i<curve.Length;i++)
                {
                    float dx=350f/(curve.Length-1);
                    var a=new Vector2(1142+(i-1)*dx,523-(float)((curve[i-1]-low)*98/span));
                    var v=new Vector2(dx,(float)((curve[i-1]-curve[i])*98/span));
                    var matrix=GUI.matrix;
                    GUI.matrix=matrix*Matrix4x4.TRS(a,Quaternion.Euler(0,0,Mathf.Atan2(v.y,v.x)*Mathf.Rad2Deg),Vector3.one);
                    FactoryGUI.Fill(new Rect(0,0,v.magnitude,3),FactoryGUI.Accent);
                    GUI.matrix=matrix;
                }

            }
        }
        finally{GUI.enabled=true;GUI.matrix=old;}
    }
    static void Highlight(FactoryMachineStation station)
    {
        var marker=new GameObject("调度定位 "+station.name);
        var beam=marker.AddComponent<LineRenderer>();
        beam.useWorldSpace=true;
        beam.widthMultiplier=.055f;
        var shader=Shader.Find("Sprites/Default");
        if(shader)
        {
            var material=new Material(shader){color=Color.cyan};
            beam.sharedMaterial=material;
            UnityEngine.Object.Destroy(material,4);
        }
        var center=station.machine.transform.position;
        beam.positionCount=49;
        for(int i=0;i<=48;i++)
        {
            float a=i*Mathf.PI/24;
            beam.SetPosition(i,center+new Vector3(Mathf.Cos(a)*1.25f,.18f,Mathf.Sin(a)*1.25f));
        }
        UnityEngine.Object.Destroy(marker,4);
    }
}
