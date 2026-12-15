"""Budget-matched, single-operator GP and GEP baselines in the same rule grammar."""
import json,random,statistics,time,hashlib
from study import OUT,run,save
from seevo import programs

ROOT=OUT/'archive'
DOMAIN=tuple(programs())

def canonical(a,op,b,m):
    if op in '+*' and a>b:a,b=b,a
    return a+op+b+':'+m

def reproduce(method,x,y,rng):
    # Binary GP tree plus a separate routing terminal. Swap a subtree, then mutate one node.
    if method=='GP':
        a,op,b,_,m=x
        cut=rng.randrange(4)
        if cut==0:a=y[0]
        elif cut==1:b=y[2]
        elif cut==2:a,op,b=y[:3]
        else:m=y[4]
        tree=[a,op,b,m]
        i=rng.randrange(4)
        tree[i]=rng.choice(('WNSUATFD','+-*/','WNSUATFD','FLB')[i])
        return canonical(*tree)
    # GEP: Karva gene, forced function head, two terminal tail symbols and a routing gene.
    def encode(p):return [p[1],p[0],p[2],p[4]]
    cut=rng.randint(1,3)
    g=encode(x)[:cut]+encode(y)[cut:]
    if rng.random()<.25:g[1],g[2]=g[2],g[1]
    i=rng.randrange(4)
    g[i]=rng.choice(('+-*/','WNSUATFD','WNSUATFD','FLB')[i])
    return canonical(g[1],g[0],g[2],g[3])

def trial(method,path,seed,base):
    start=time.monotonic()
    rng=random.Random(seed)
    scores={}
    history=[]
    curve=[base]
    for gen in range(4):
        parents=sorted(scores,key=scores.get)[:4]
        for _ in range(4):
            for attempt in range(50):
                p=reproduce(method,*rng.sample(parents,2),rng) if len(parents)>=2 else rng.choice(DOMAIN)
                if p in DOMAIN and p not in scores:break
            else:p=rng.choice([k for k in DOMAIN if k not in scores])
            row=dict(generation=gen,program=p)
            try:
                scores[p]=row['score']=run(path,dict(name=method,source=method,program=p))['makespan']
            except Exception as e:row['error']=str(e)
            history.append(row)
        curve.append(min([base,*scores.values()]))
    return dict(history=history,curve=curve,best=curve[-1],validRate=len(scores)/16,
                elapsed=time.monotonic()-start,firstBest=curve.index(curve[-1])-1)

def compare(seeds):
    cases=[]
    for seed in seeds:
        path=ROOT/f'case-{seed}.json'
        data=json.loads((ROOT/f'run-{seed}.json').read_text(encoding='utf8'))
        assert data['completed'] and data['sha256']==hashlib.sha256(path.read_bytes()).hexdigest()
        assert len(data['rounds'])==3 and len(data['initialization']['candidates'])==4
        base=data['baseline']
        metrics={name:trial(name,path,seed,base) for name in ('GP','GEP')}
        curve=[base]+data['curve']
        metrics['SeEvo']=dict(curve=curve,best=curve[-1],firstBest=curve.index(curve[-1])-1,
            elapsed=data['elapsed'],calls=data['calls'],validRate=(sum(x['valid'] for x in data['rounds'])+
                sum(bool(c.get('valid')) for c in data['initialization']['candidates']))/16)
        scores={k:v['best'] for k,v in metrics.items()}
        scores['fourBaseline']=base
        ref=min(scores.values())
        cases.append(dict(seed=seed,metrics=metrics,scores=scores,gap={k:v/ref-1 for k,v in scores.items()}))
        print(seed,scores,flush=True)
    summary={k:dict(bestCount=sum(c['gap'][k]==0 for c in cases),
                    meanGap=statistics.mean(c['gap'][k] for c in cases),
                    meanGain=statistics.mean(1-c['scores'][k]/c['scores']['fourBaseline'] for c in cases))
             for k in cases[0]['scores']}
    save(OUT/'evolution-compare.json',dict(cases=cases,summary=summary))
    print(summary)

if __name__=='__main__':compare(range(50,55))
