"""Compare completed Unity runs with the same stock, order and disturbance setup."""
from pathlib import Path
import argparse, csv, json, statistics
from collections import defaultdict

def summarize(paths,output):
    rows=[]
    for path in paths:
        data=json.loads(path.read_text(encoding='utf-8-sig'))
        if not data['finished'] or data['deliverySeconds']<=0:
            raise ValueError(f'Incomplete run: {path}')
        if data.get('scenarioChanged'):
            raise ValueError(f'Order, availability, policy or timing changed: {path}')
        if data['operations']!=24 or data['delivered']!=12:
            raise ValueError(f'Expected 12 deliveries / 24 operations: {path}')
        stages=defaultdict(list)
        for row in data['phases']:
            stages[row['stage']].append(row)
        if len(stages['回程上架'])!=12 or len(stages['送料'])!=24:
            raise ValueError(f'Missing phases: {path}')
        waits = [''] * 4
        if 'intervals' in data:
            spans = defaultdict(float)
            transfers = defaultdict(list)
            for segment in data['intervals']:
                duration = segment['end'] - segment['start']
                history = transfers[segment['attempt']]
                if duration < 0 or (history and history[-1]['end'] != segment['start']):
                    raise ValueError(f'Broken transfer timeline: {path}')
                history.append(segment)
                spans[segment['stage']] += duration
            if len(transfers) != 24 or any(
                t[0]['stage'] != '平台接收' or t[-1]['stage'] != '推车接盘' for t in transfers.values()
            ):
                raise ValueError(f'Missing transfers: {path}')
            waits = [round(spans['接力送料'] + spans['接力退盘'], 2)] + [
                round(spans[k], 2) for k in ('等待上料臂', '等待退盘平台与机械臂', '等待推车')]
        rows.append([data['rule'],round(data['predicted'],2),round(data['deliverySeconds'],2),
                     round(data['delta'],2),round(100*data['delta']/data['deliverySeconds'],2),
                     round(100*data['utilization'],2),round(data['transportSeconds'],2),
                     round(data['deviceWorkflowSeconds'],2),data['peakParallel'],
                     round(statistics.mean(x['actual'] for x in stages['送料']),2), *waits])
    with output.open('w',encoding='utf-8-sig',newline='') as stream:
        w=csv.writer(stream)
        w.writerow(['策略','预测秒','末件上架秒','实际减预测秒','偏差占实际%','七台加工利用率%',
                    '移动秒含吊具回位','等待秒含设备动作','峰值并行','平均送料秒',
                    '累计接力秒','累计等上料臂秒','累计等退盘资源秒','累计等推车秒'])
        w.writerows(sorted(rows,key=lambda row:row[2]))

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('reports',nargs='+',type=Path)
    parser.add_argument('--output',type=Path,default=Path('ValidationReports/RouteDemo/comparison.csv'))
    args=parser.parse_args()
    args.output.parent.mkdir(parents=True,exist_ok=True)
    summarize(args.reports,args.output)
