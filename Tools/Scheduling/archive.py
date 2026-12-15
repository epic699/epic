"""Train on independent seeds; index only evaluated rules with provenance."""
import json,sys,hashlib
from study import OUT,save,generate,evolve,run

ROOT=OUT/'archive'

def train(seed,rounds):
    path=ROOT/f'case-{seed}.json'
    report=ROOT/f'run-{seed}.json'
    save(path,generate(seed))
    evolve(path,rounds,True,run,save,report,seed=seed,discover=True)

def collect():
    rules={}
    for path in sorted(ROOT.glob('run-*.json')):
        data=json.loads(path.read_text(encoding='utf8'))
        if not data['completed']:continue
        seed=data['seed']
        case=ROOT/f'case-{seed}.json'
        if hashlib.sha256(case.read_bytes()).hexdigest()!=data['sha256']:raise ValueError(case)
        for entry in data['library']:
            r=entry['rule']
            p=r.get('program')
            if not p or r['source']!='Qwen2.5:7B' or entry['score']>data['baseline']:continue
            if p not in rules:
                rules[p]=dict(rule=dict(r,name='K-'+p),version=2,created=entry['created'],evidence=[])
            rules[p]['evidence'].append(dict(seed=seed,name=r['name'],score=entry['score'],
                baseline=data['baseline'],improvement=1-entry['score']/data['baseline']))
    for entry in rules.values():
        entry['bestGain']=max(x['improvement'] for x in entry['evidence'])
    ranked=sorted(rules.values(),key=lambda x:(-len(x['evidence']),-x['bestGain'],x['rule']['program']))
    save(OUT/'knowledge.json',dict(version=2,size=len(ranked),library=ranked))
    print('Unique qualified programs:',len(ranked),flush=True)

def verify():
    data=json.loads((OUT/'knowledge.json').read_text(encoding='utf8'))
    assert len({x['rule']['program'] for x in data['library']})==data['size']
    count=0
    for x in data['library']:
        assert x['evidence']
        for e in x['evidence']:
            path=ROOT/("case-%d.json"%e['seed'])
            assert run(path,x['rule'])['makespan']==e['score']<=e['baseline']
            count+=1
    print('Confirmed',data['size'],'programs and',count,'scores')

if __name__=='__main__':
    ROOT.mkdir(exist_ok=True)
    if sys.argv[1:]==['--verify']:
        verify()
        sys.exit(0)
    for seed in map(int,sys.argv[1:]):
        train(seed,3)
        collect()
    if len(sys.argv)==1:collect()
