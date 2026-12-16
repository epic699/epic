"""Event-driven logistics reservation and dynamic hold regression."""
import json,tempfile,subprocess
from pathlib import Path
from study import run,save,dot,P
with tempfile.TemporaryDirectory() as tmp:
    path=Path(tmp)/'case.json'
    data=dict(machines=[dict(id=1),dict(id=2)],jobs=[
        dict(id='A',route=[dict(options=[dict(machine=1,seconds=10,handling=5)])]),
        dict(id='B',route=[dict(options=[dict(machine=2,seconds=10,handling=5)])])])
    save(path,data)
    r=run(path,0)
    assert r['makespan']==20 and [b['end'] for b in r['bars']]==[15,20]
    assert r==run(path,0)
    data['events']=[dict(kind='hold',at=0,job='A'),dict(kind='release',at=30,job='A')]
    save(path,data)
    r=run(path,0)
    assert r['makespan']==45
    data['jobs'][0]['route'][0]['options'][0]['handling']=-1
    save(path,data)
    try:run(path,0)
    except ValueError:pass
    else:raise AssertionError('negative transport accepted')
    # A stopped line must wait for repair. A second job can use the other pallet
    # during a cut, but the third must wait for one of the two to return.
    data.update(liveRoute=True,events=[dict(kind=k,at=a,machine=m)
        for m in (1,2,3) for k,a in [('down',0),('up',30)]],
        machines=[dict(id=i) for i in (1,2,3)],
        jobs=[dict(id=str(i),arrival=1,route=[dict(prepare=True,options=[
            dict(machine=i,seconds=200,area=i,handling=10,setup=2)])]) for i in (1,2,3)])
    save(path,data)
    result=run(path,0)
    a,b,c=result['bars']
    assert a['start']==b['start']==30 and c['start']==min(a['end'],b['end'])
    assert a['end']==30+49+16+34+10+42+202+42+8+10+47
    assert b['end']>a['end'] and result['makespan']==c['end']
    assert result==run(path,0)
    data['events']=[e for e in data['events'] if e['kind']=='down']
    save(path,data)
    try:run(path,0)
    except ValueError as e:assert 'unfinished' in str(e)
    else:raise AssertionError('offline line finished')
    # 10 s of extra cutting beats a round trip via the bridge.
    direct=dict(machine=2,area=2,seconds=20)
    relay=dict(machine=1,area=2,seconds=10,relay=True)
    data.update(events=[],jobs=[dict(id='tray',route=[dict(options=[relay,direct])])])
    save(path,data)
    chosen=run(path,0)
    assert chosen['bars'][0]['machine']==2
    data['machines'][1]['offline']=True
    save(path,data)
    assert run(path,0)['makespan']==chosen['makespan']+92-10
    archive=Path(tmp)/'library.json'
    duplicate=dict(rule=dict(name='valid',source='test',program='S*W:F'))
    save(archive,dict(library=[None,dict(rule=dict(name='bad',source='test',program='?')),
                               duplicate,duplicate]))
    def review():
        return json.loads(subprocess.check_output([dot,str(P/'bin/Debug/net8.0/Schedule.dll'),
                                                   '--review',str(path),str(archive)]))
    tied=review()
    assert len(tied['candidates'])==1 and tied['rejected']==2
    assert tied['winner']==tied['baseline'] and tied['winner']['rule']['name']=='SPT-v1'
    data['machines'][0]['offline']=True
    save(path,data)
    assert review()['winner'] is None
    save(archive,dict(library=[]))
    data['machines'][0]['offline']=False
    save(path,data)
    assert review()['winner']==tied['baseline']
print('Shared operator reservations, delayed release and validation passed')

