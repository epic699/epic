"""Bounded SeEvo variant. Model decisions are data, never Python or C# source."""
import hashlib, itertools, json, platform, random, time, urllib.request
from datetime import datetime, timezone
from pathlib import Path

MODEL='qwen2.5:7b'
LANG=('最小化全体完工秒数，越小越好。规则如 W+S:F，最多两个运算符且从左到右计算，冒号前得分最高的工件先做。'
      'W剩余总工时 N剩余工序 S短工时 U急单 A订单等待 T交期紧迫 F机床稀缺 D长工时。'
      '/表示除以(1+右项)。冒号后机床策略 F最快 L累计负载最低 B负载加工时最低。')
BASE={'SPT-v1':'S','EDD-v1':'T','MOR-v1':'N','急单优先-v1':'U'}
def code(r):
    return r['rule'].get('program') or BASE[r['rule']['name']]

def programs(deep=False):
    for a,b in itertools.permutations('WNSUATFD',2):
        for op,m in itertools.product('+-*/','FLB'):
            if op in '+*' and a>b:continue
            yield a+op+b+':'+m
            if deep:
                for c in 'UFT':
                    if c not in (a,b):yield a+op+b+'+'+c+':'+m

def ask(prompt,schema,seed,timeout):
    data=dict(model=MODEL,stream=False,prompt=LANG+prompt,format=schema,
              options=dict(seed=seed,temperature=.65,num_ctx=3072,num_predict=120))
    request=urllib.request.Request('http://127.0.0.1:11434/api/generate',
        json.dumps(data).encode(),{'Content-Type':'application/json'})
    with urllib.request.urlopen(request,timeout=timeout) as f:
        return json.loads(json.load(f)['response'])

def compare(a,b):
    def ends(r):
        return {bar['job']:bar['end'] for bar in r['bars']}
    x,y=ends(a),ends(b)
    j=max(x,key=lambda k:abs(x[k]-y[k]))
    def trace(r):
        bar=max((v for v in r['bars'] if v['job']==j),key=lambda v:v['end'])
        return f"机床{bar['machine']} 开始{bar['start']} 物流{bar['handling']}秒"
    return (f"以下是观测，原因只是假设。{trace(a)} 对比 {trace(b)}。{code(a)} 总时长 {a['makespan']} 秒，{code(b)} 总时长 {b['makespan']} 秒。"
            f"工件 {j} 分别在 {x[j]}、{y[j]} 秒完工。")

def evolve(path,rounds,local,run,save,out,*,ablate=False,seeds=(),seed=42,discover=False):
    start=time.monotonic()
    now=lambda:datetime.now(timezone.utc).isoformat()
    rep=dict(version=2,instance=str(path),sha256=hashlib.sha256(Path(path).read_bytes()).hexdigest(),
             model=MODEL if local else 'offline',seed=seed,ablate=ablate,created=now(),
             calls=0,history=[],curve=[],alerts=[],rounds=[],target=60,completed=False)
    pop={}
    stamps={}
    research={}  # scored children may reproduce, never deploy failed rules
    seen=set()
    memory=[]
    failures=0
    def add(r):
        k=code(r)
        pop[k]=r
        stamps[k]=now()
        seen.add(k)
    def rank():return sorted(pop.values(),key=lambda r:r['makespan'])
    for i in range(4):add(run(path,i))
    if not rank()[0]['bars']:raise ValueError('empty instance')
    baseline=rep['baseline']=rank()[0]['makespan']
    rep['warmStart']=[]
    rep['hardware']=platform.processor()
    for rule in seeds:
        try:
            r=run(path,rule)
            if code(r) not in seen and r['makespan']<=baseline:add(r)
            rep['warmStart'].append(dict(rule=rule,score=r['makespan'],accepted=code(r) in pop))
        except Exception as e:rep['warmStart'].append(dict(error=str(e)))
    def call(row,key,prompt,props):
        if not local:raise RuntimeError('model disabled')
        remaining=deadline-time.monotonic()
        if remaining<=0:raise TimeoutError('round deadline')
        t=time.monotonic()
        rep['calls']+=1
        row['calls']+=1
        row[key+'Prompt']=prompt
        try:
            result=ask(prompt,dict(type='object',properties=props,required=list(props),
                additionalProperties=False),seed+gen*100+step*10+row['calls'],remaining)
            if set(result)!=set(props):raise ValueError('invalid fields')
            return result
        finally:row[key+'Seconds']=time.monotonic()-t
    if discover:
        # Separate initialization budget; diversify around the best of four seed features.
        gen=step=0
        deadline=time.monotonic()+60
        init=rep['initialization']=dict(calls=0,candidates=[])
        feature=code(rank()[0])
        options={f'family{i}':dict(type='string',enum=[
            p for p in programs() if p[1]==op and feature in p[:3:2] and p[4]=='F'])
            for i,op in enumerate('+-*/')}
        try:
            prompt=f'基线特征 {feature} 最好。分别选加、减、乘、除四类规则，重视剩余任务量与资源瓶颈。'+str([x['enum'] for x in options.values()])
            starting=call(init,'seed',prompt,options)
            for key,p in starting.items():
                candidate=dict(program=p)
                init['candidates'].append(candidate)
                try:
                    if p not in options[key]['enum']:raise ValueError('invalid initial rule')
                    r=run(path,dict(program=p,name='Init-'+key[-1],source='Qwen2.5:7B'))
                    seen.add(p)
                    research[p]=r
                    candidate.update(score=r['makespan'],valid=True)
                    if r['makespan']<=baseline:add(r)
                    else:candidate['error']='worse than baseline'
                except Exception as e:candidate['error']=str(e)
        except Exception as e:init['error']=str(e)
    rep['initialBest']=rank()[0]['makespan']
    rep['curve'].append(rep['initialBest'])
    for gen in range(1,rounds+1):
        begin=time.monotonic()
        deadline=(start if out.stem=='online' else begin)+60
        rng=random.Random(seed+gen)
        pool=sorted({**research,**pop}.values(),key=lambda r:r["makespan"])[:20]
        a,b=sorted(rng.sample(pool,2),key=lambda r:r['makespan'])
        children=[]
        def stage(title,parents,evidence,instruction,groups):
            nonlocal failures
            row=dict(generation=gen,stage=title,parents=list(map(code,parents)),evidence=evidence,
                     instruction=instruction,calls=0,candidates=[])
            rep['history'].append(row)
            tick=time.monotonic()
            valid=[]
            try:
                advice=call(row,'reflection',evidence+instruction+'用中文一句话给出可能原因和改进方向，限45字。',
                    {'advice':dict(type='string')})['advice']
                if not isinstance(advice,str) or not advice.strip():raise ValueError('empty reflection')
                row['reflection']=advice
                row['feedback']=evidence+instruction+advice
                choices={}
                for i,group in enumerate(groups):
                    pool=[p for p in group if p not in seen]
                    if not pool:raise ValueError('neighborhood exhausted')
                    choices['child'+str(i)]=dict(type='string',enum=rng.sample(pool,min(16,len(pool))))
                prompt=row['feedback']+'根据建议从每组选择一条新规则。'+str({k:v['enum'] for k,v in choices.items()})
                picks=call(row,'generation',prompt,choices)
                for key,p in picks.items():
                    candidate=dict(program=p)
                    row['candidates'].append(candidate)
                    t=time.monotonic()
                    try:
                        if p not in choices[key]['enum'] or p in seen:raise ValueError('invalid or duplicate')
                        rule=dict(program=p,name=('Live' if out.stem=='online' else 'SE')+f'{gen}-{step}{key[-1]}',source='Qwen2.5:7B')
                        remaining=deadline-t
                        if remaining<=0:raise TimeoutError('round deadline')
                        r=run(path,rule,min(8,remaining))
                        if time.monotonic()>deadline:raise TimeoutError('late result')
                        seen.add(p)
                        candidate.update(score=r['makespan'],valid=True)
                        valid.append(r)
                        research[p]=r
                        if r['makespan']>baseline:raise ValueError('worse than baseline')
                        add(r)
                        candidate['accepted']=True
                        failures=0
                    except Exception as e:
                        candidate['error']=str(e)
                        failures+=1
                        if failures==3:rep['alerts'].append(gen)
                    finally:candidate['evaluation']=time.monotonic()-t
            except Exception as e:
                row['error']=str(e)
                failures+=1
                if failures==3:rep['alerts'].append(gen)
            row['elapsed']=time.monotonic()-tick
            row['best']=rank()[0]['makespan']
            if title!='集体' and valid:
                memory.append(f"{title} {row['reflection']} 实测 "+','.join(f"{code(r)}={r['makespan']}" for r in valid))
            return valid
        universe=list(programs(deep=True))
        def genes(r):return set(code(r)[:3:2])
        def crosses(r,s):
            return [p for p in universe if set(p[:3:2])&genes(r) and set(p[:3:2])&genes(s)]
        def nearby(r):
            if len(code(r))==1:return [p for p in universe if code(r) in p[:3:2]]
            return [p for p in universe if len(p)==len(code(r)) and sum(x!=y for x,y in zip(p,code(r)))==1]
        step=1
        cross=crosses(a,b)
        # Disjoint menus prevent identical siblings.
        rng.shuffle(cross)
        children=stage('协同',[a,b],compare(a,b),'结合双方有效特征，交叉出两个不同子代。',
                       [cross[::2],cross[1::2]])
        step=2
        if ablate:
            stage('独立探索',[], '不提供父子成绩。','独立探索新组合。',[universe])
        elif children:
            c=min(children,key=lambda r:r['makespan'])
            direction='强化改进，保留有效特征。' if c['makespan']<a['makespan'] else '停滞或退步，反向调整，避免重复失败。'
            stage('自身',[a,c],'父到子：'+compare(a,c),direction,[nearby(c)])
        else:
            rep['history'].append(dict(generation=gen,stage='自身',calls=0,error='no evaluated child',candidates=[]))
        step=3
        best=rank()[0]
        stage('集体',[best],f"历代最佳 {rep['curve']}，当前最优 {code(best)}={best['makespan']}。"+'。'.join(memory[-10:]),
              '总结有效和无效方向，变异当前最优。',[nearby(best)])
        rows=rep['history'][-3:]
        rep['curve'].append(rank()[0]['makespan'])
        rep['rounds'].append(dict(seconds=time.monotonic()-begin,calls=sum(x['calls'] for x in rows),
            valid=sum(bool(c.get('valid')) for x in rows for c in x['candidates'])))
        rep.update(elite=rank()[0]['rule'],elapsed=time.monotonic()-start,size=len(pop),
            completed=gen==rounds,validRate=sum(x['valid'] for x in rep['rounds'])/(4*gen),
            library=[dict(rule=r['rule'],score=r['makespan'],created=stamps[code(r)],version=2) for r in rank()])
        rep['within60']=sum(x['seconds']<=60 and x['valid']==4 for x in rep['rounds'])/gen
        save(out,rep)
        print(out.name,gen,rep['curve'],len(pop),rep['rounds'][-1],flush=True)
    return rep
