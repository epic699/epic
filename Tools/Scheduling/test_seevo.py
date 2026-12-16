"""Regression checks using the actual isolated scheduler; Ollama not required."""
import json, tempfile
from pathlib import Path
from unittest.mock import patch
from study import P, run, save
from seevo import evolve

path=P/'demo.json'
def rule(p):
    return dict(name='probe',program=p,source='test')

for bad in ('S*W+A+U:F','S*W?A:B','S*S:F','S+W:X','file:','S+W:F!','S?W:F','A+Y:F'):
    try:run(path,rule(bad))
    except ValueError:pass
    else:raise AssertionError(bad)
for p in ('S*W+U:L','S-F/T:B','S*W:L','F/T:B','N-A:F','D+U:F'):
    a=run(path,rule(p))
    assert a==run(path,rule(p))
    assert all(abs(sum(b['probabilities'])-1)<1e-8 for b in a['bars'])

with tempfile.TemporaryDirectory() as tmp:
    out=Path(tmp)/'report.json'
    off=evolve(path,2,False,run,save,out)
    assert off['calls']==0 and off['alerts'] and off['size']==4 and off['within60']==0
    def answer(prompt,schema,seed,timeout):
        return {k:v['enum'][0] if 'enum' in v else 'test reflection' for k,v in schema['properties'].items()}
    with patch('seevo.ask',side_effect=answer):
        for ablate in (False,True):
            data=evolve(path,2,True,run,save,out,ablate=ablate)
            assert data['calls']==12 and data['validRate']==1
            assert data['curve']==sorted(data['curve'],reverse=True)
            for a,b,c in zip(*[data['history'][i::3] for i in range(3)]):
                assert len(a['candidates'])==2 and len(b['candidates'])==len(c['candidates'])==1
                if not ablate:
                    assert b['parents'][1] in [x['program'] for x in a['candidates']]
                    assert b['reflection'] in c['evidence']
                else:assert not b['parents']
            assert len(data['library'])==data['size']
    with patch('seevo.ask',side_effect=TimeoutError('simulated')):
        failed=evolve(path,1,True,run,save,out)
        assert failed['size']==4 and not failed['validRate']
    # Explicit machine tradeoff: M1 has 10 s prior load at the second arrival.
    sample=Path(tmp)/'routing.json'
    save(sample,dict(machines=[dict(id=1),dict(id=2)],jobs=[
        dict(id='first',route=[dict(options=[dict(machine=1,seconds=10)])]),
        dict(id='second',arrival=11,route=[dict(options=[dict(machine=1,seconds=1),dict(machine=2,seconds=3)])])]))
    assert [run(sample,rule('S*W:'+m))['bars'][-1]['machine'] for m in 'FLB']==[1,2,2]
print('SeEvo checks passed')
