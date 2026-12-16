"""Run with Python 3.9+ beside the unmodified rerun reports. No external packages."""
from pathlib import Path
import statistics, json
base=Path(__file__).resolve().parent
def check(condition,detail):
    if not condition:raise ValueError(detail)
def load(tag):
    return json.loads((base/('rerun-'+tag+'.json')).read_text(encoding='utf-8-sig'))
def sample(tag):
    d=load(tag)
    n=14 if 'stress' in tag else 12
    transfers=n*2+int(n==14)
    check(d['finished'] and d['delivered']==n and d['operations']==2*n,tag+' incomplete')
    check(d['attempts']==d['completedTransfers']==transfers,tag+' transfer count')
    check(0<d['deliverySeconds']<=d['simulationSeconds'],tag+' clock')
    check('AUTO PASS' in (base/('rerun-'+tag+'.txt')).read_text('utf-8-sig'),tag+' missing pass')
    print('%-20s %8.3f s  %2d jobs  %2d operations  %2d trips  %s' % (tag,d['deliverySeconds'],n,d['operations'],transfers,d['finalRule']))
    return d['deliverySeconds']
median=lambda name:statistics.median(sample(name+suffix) for suffix in ('','-2','-3'))
normal=median('edd'),median('adaptive')
edd,spt,adapt=[sample(x+'-stress') for x in ('edd','spt','adaptive')]
events=load('adaptive-stress-decisions')
rules=[e['source'] for e in events if e['eventType']=='SeEvoReview']
check(rules==['SPT-v1','EDD-v1','K-S*W:F'],'unexpected review sequence '+str(rules))
print(' -> '.join(rules))
for label,ref,value in (('normal median vs EDD',*normal),('stress vs EDD',edd,adapt),('stress vs SPT',spt,adapt)):
    print('%s  %+.3f s  %+.3f%%'%(label,ref-value,100*(ref-value)/ref))
print('PASS. Positive values mean time saved. Stress results are single runs.')
