"""Run from the project root. All model traffic stays on loopback."""
import json, pathlib, random, subprocess, time, sys, os
P=pathlib.Path(__file__).resolve().parent
OUT=P.parents[1]/'ValidationReports'/'Scheduling'
OUT.mkdir(parents=True,exist_ok=True)
dot=os.getenv('EPIC_DOTNET',r'C:\Program Files\Unity\Hub\Editor\6000.6.0f1\Editor\Data\DotNetSdk\dotnet.exe')
if not pathlib.Path(dot).exists(): dot='dotnet'
subprocess.run([dot,'build',str(P/'Schedule.csproj'),'-v:q','--nologo'],check=True,stdout=sys.stderr)

def save(path,data):
    temp=path.with_suffix('.tmp')
    temp.write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf8')
    temp.replace(path)

def run(path,rule,timeout=8):
    p=subprocess.run([dot,str(P/'bin/Debug/net8.0/Schedule.dll'),str(path),json.dumps(rule,ensure_ascii=False)],
                     capture_output=True,timeout=timeout)
    if p.returncode: raise ValueError(p.stderr.decode(errors='replace')[:300])
    r=json.loads(p.stdout)
    if r['waiting']: raise ValueError('unfinished '+str(r['waiting']))
    return r

def generate(seed):
    g=random.Random(seed)
    n=g.randint(5,10)
    jobs=[]
    for i in range(g.randint(3,10)):
        at=i*900
        for k in range(g.randint(10,20)):
            route=[]
            for _ in range(g.randint(5,7)):
                area=g.choice([list(range(1,n//2+1)),list(range(n//2+1,n+1))])
                options=[dict(machine=m,seconds=g.randint(20,60)*60)
                         for m in g.sample(area,g.randint(1,min(3,len(area))))]
                route.append(dict(options=options,delta=g.randint(-120,120)))
            jobs.append(dict(id=f'{i+1:02}-{k+1:02}',arrival=at,due=at+g.randint(6,24)*3600,urgent=i==1,route=route))
    events=[]
    for i in range(g.randint(0,3)):
        m=g.randint(1,n)
        t=i*7200+g.randint(600,3600)
        events.extend([dict(kind='down',at=t,machine=m),dict(kind='up',at=t+600,machine=m)])
    return dict(seed=seed,machines=[dict(id=i+1) for i in range(n)],jobs=jobs,events=events)

from seevo import evolve

def study(path,rounds,model,mode='study'):
    if rounds<1:raise ValueError("positive rounds required")
    seeds=[dict(name="SW-v1",source="人工组合",program="S*W:F")] if "--seed-rule" in sys.argv else []
    archive=OUT/('discover.json' if '--discover' in sys.argv else 'study.json')
    if mode=='online':
        # Validate these programs on the incoming job mix before admitting them.
        unique={}
        for source in (OUT/'knowledge.json',archive):
            if not source.exists():continue
            for entry in json.loads(source.read_text(encoding='utf8'))['library']:
                r=entry['rule']
                if r.get('program'):unique.setdefault(r['program'],r)
        seeds=list(unique.values())[:20]
    return evolve(path,rounds,model,run,save,OUT/(mode+'.json'),ablate=mode.endswith('ablate'),seeds=seeds,discover=mode.startswith('discover'))

if __name__=='__main__':
    cmd,*args=sys.argv[1:]
    if cmd=='generate':
        for seed in range(int(args[0]),int(args[0])+int(args[1])):save(OUT/f'{seed}.json',generate(seed))
    elif cmd=='eval':
        print(json.dumps(run(args[0],int(args[1]) if args[1].isdigit() else json.loads(pathlib.Path(args[1]).read_text(encoding='utf-8-sig')))))
    elif cmd in ('study','ablate','online','discover','discover-ablate'):study(args[0],int(args[1]),'--local' in args,cmd)
    elif cmd=='verify':
        instance=OUT/'scene-instance.json'
        scene=json.loads((OUT/'scene-plan.json').read_text(encoding='utf-8-sig'))
        result=run(instance,0)
        # Unity serializes unset strings as empty, older reports omitted program entirely.
        if not scene['rule'].get('program'):scene['rule']['program']=None
        for bar in scene['bars']:bar.setdefault('handling',0)
        assert scene==result==run(instance,0)==run(instance,0)
        print('Scene and CLI results match, including probabilities and trace.')
    elif cmd=='replay':
        start,end=map(float,args[1:3])
        with open(args[0],encoding='utf-8-sig') as f:
            for line in f:
                e=json.loads(line)
                if start<=e['simulationSeconds']<=end:
                    print(e['simulationSeconds'],e['eventType'],e['objectId'],e['message'])
    elif cmd=='compare':
        rows=[]
        for path in args:
            for rule in range(4):
                tick=time.monotonic()
                row=dict(path=path,rule=rule)
                try:
                    r=run(path,rule)
                    row.update(makespan=r['makespan'],planned=r['planned'],actual=r['actual'],utilization=r['utilization'])
                except Exception as e:row['error']=str(e)
                row['wallSeconds']=time.monotonic()-tick
                rows.append(row)
            valid=[x for x in rows[-4:] if 'makespan' in x]
            if valid:
                ref=min(x['makespan'] for x in valid)
                for x in valid:x['gapToBestOfFour']=(x['makespan']-ref)/max(ref,1e-9)
        save(OUT/'compare.json',rows)
    elif cmd=='test':
        path=P/'demo.json'
        for i,first in enumerate('ABC'):
            r=run(path,i)
            assert r==run(path,i)==run(path,i) and r['bars'][0]['job']==first
            assert r['bars'][0]['end']==r['bars'][0]['actual']+5
            save(OUT/f'demo-{i}.json',r)
            print(i,first,r['makespan'])
        try:run(path,dict(name='bad',source='test',shortest=-1))
        except ValueError:print('invalid rejected')
        else:raise AssertionError()
    else:raise ValueError(cmd)
