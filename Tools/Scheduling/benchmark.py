"""Frozen transfer: train once, never tune against test jobs. Run from repo root."""
import json, hashlib, statistics
from study import OUT, run, generate, save

def load(name):
    return json.loads((OUT/name).read_text(encoding='utf-8-sig'))

def learned(report):
    # Predeclare model-first tie breaking, also used by the console.
    eligible=[x for x in report['library'] if x['rule']['source']=='Qwen2.5:7B']
    best=min(eligible,key=lambda x:x['score'],default=None)
    return best['rule'] if best and best['score']<=report['curve'][-1] else report['elite']

def benchmark():
    full,control=load('study.json'),load('ablate.json')
    for key in ('sha256','seed','model','initialBest','calls','baseline'):
        assert full[key]==control[key],key
    assert full['completed'] and control['completed'] and control['ablate'] and not full['ablate']
    assert full['sha256']==hashlib.sha256((OUT/'42.json').read_bytes()).hexdigest()
    methods=dict(SPT=0,EDD=1,MOR=2,urgent=3,SW=dict(name='SW-v1',program='S*W:F',source='人工组合'),
                 SeEvo=learned(full),withoutSelf=learned(control))
    rows=[]
    for seed in range(42,49):
        path=OUT/f'{seed}.json'
        if not path.exists():save(path,generate(seed))
        scores={}
        for name,rule in methods.items():
            result=run(path,rule)
            scores[name]=result['makespan']
        ref=min(scores.values())
        rows.append(dict(seed=seed,scores=scores,reference=ref,
                         gap={k:(v-ref)/ref for k,v in scores.items()}))
        print(seed,scores,flush=True)
    test=rows[1:]
    summary={k:dict(meanGap=statistics.mean(r['gap'][k] for r in test),
                    best=sum(r['gap'][k]==0 for r in test)) for k in methods}
    save(OUT/'transfer.json',dict(methods=methods,train=rows[0],test=test,summary=summary,
         convergence=[r['curve'].index(min(r['curve'])) for r in (full,control)]))

if __name__=='__main__':benchmark()
