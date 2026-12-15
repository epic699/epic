"""Event-driven logistics reservation and dynamic hold regression."""
import json,tempfile
from pathlib import Path
from study import run,save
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
print('Shared operator reservations, delayed release and validation passed')

