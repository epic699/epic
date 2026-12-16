"""Matched local-model trials and locked out-of-sample scheduling evaluation."""
import hashlib, json, statistics as st, subprocess, sys
from study import OUT, P, dot, generate, save, run, evolve

root=OUT/'holdout'
root.mkdir(exist_ok=True)
def read(name):
    return json.loads((root/name).read_text(encoding='utf-8-sig'))

def case(seed,kind):
    x=generate(seed)
    x['events']=[]
    for j in x['jobs']:j['urgent']=False
    j=x['jobs'][0]
    if kind=='down':
        m=j['route'][0]['options'][0]['machine']
        x['events']=[dict(kind=k,at=a,machine=m) for k,a in [('down',300),('up',2100)]]
    if kind=='urgent':
        x['events']=[dict(kind='urgent',at=60+i*120,job=v['id']) for i,v in enumerate(x['jobs'][1:4])]
    if kind=='delay':
        x['events']=[dict(kind=k,at=a,job=v['id']) for v in x['jobs'][:4] for k,a in [('hold',0),('release',2400)]]
    save(root/f'{seed}.json',x)
    return str(root/f'{seed}.json')

kinds=['normal']*2+['down','urgent','delay']
def train():
    paths=[case(1000+i,k) for i,k in enumerate(kinds*4)]
    for i in range(3):
        for mode in ['full','control']:
            out=root/f'{mode}{i}.json'
            print(out,flush=True)
            evolve(paths[i],1,True,run,save,out,seed=70+i,ablate=mode=='control',
                   seeds=[dict(name='SW-v1',program='S*W:F',source='人工组合')])

def batch(paths,rules):
    save(root/'rules.json',rules)
    (root/'paths.txt').write_text('\n'.join(paths),encoding='utf8')
    out=subprocess.check_output([dot,str(P/'bin/Debug/net8.0/Schedule.dll'),'--batch',
        str(root/'rules.json'),str(root/'paths.txt')],timeout=600)
    return [json.loads(line) for line in out.splitlines()]

def evaluate():
    paths=[str(root/f'{1000+i}.json') for i in range(20)]
    rules=[dict(name=k,source='人工',**{w:1}) for k,w in zip(['SPT','EDD','MOR','Urgent'],['shortest','earliest','remaining','urgent'])]
    stats={}
    trials={mode:[read(f'{mode}{i}.json') for i in range(3)] for mode in ['full','control']}
    for a,b in zip(*trials.values()):
        assert all(a[k]==b[k] for k in ('sha256','initialBest','seed','calls','model','baseline'))
        assert a['completed'] and b['completed'] and a['calls']==6
    for mode,group in trials.items():
        pool={v['rule']['program']:v['rule'] for r in group for v in r['library'] if v['rule'].get('program')}
        candidates=list(pool.values())
        scores=batch(paths,candidates)
        means=[st.mean(col) for col in zip(*scores)]
        rules.append(candidates[means.index(min(means))])
        elapsed=[r['elapsed'] for r in group]
        stats[mode]=dict(train=dict(zip(pool,means)),calls=sum(r['calls'] for r in group),
            valid=st.mean(r['validRate'] for r in group),median=st.median(elapsed),p95=max(elapsed))
    save(root/'frozen.json',dict(rules=rules,training=stats))
    digest=hashlib.sha256((root/'frozen.json').read_bytes()).hexdigest()
    labels=kinds*20
    test=batch([case(2000+i,k) for i,k in enumerate(labels)],read('frozen.json')['rules'])
    summary={}
    for label in ['all','normal','down','urgent','delay']:
        group=[r for r,k in zip(test,labels) if label in ('all',k)]
        summary[label]=dict(mean=list(map(st.mean,zip(*group))))
        for ref in ['control','bestTraditional']:
            diffs=[v[4]-(v[5] if ref=='control' else min(v[:4])) for v in group]
            summary[label][ref]=[sum(d<0 for d in diffs),diffs.count(0),sum(d>0 for d in diffs)]
    save(root/'results.json',dict(sha256=digest,summary=summary,rows=test,labels=labels))
    print(summary)
if __name__=='__main__':
    if '--reuse' not in sys.argv:train()
    evaluate()
