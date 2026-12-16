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
        if data['operations']!=24 or data['delivered']!=12:
            raise ValueError(f'Expected 12 deliveries / 24 operations: {path}')
        stages=defaultdict(list)
        for row in data['phases']:
            stages[row['stage']].append(row)
        if len(stages['回程上架'])!=12 or len(stages['送料'])!=24:
            raise ValueError(f'Missing phases: {path}')
        rows.append([data['rule'],round(data['predicted'],2),round(data['deliverySeconds'],2),
                     round(data['delta'],2),round(100*data['delta']/data['deliverySeconds'],2),
                     round(100*data['utilization'],2),round(data['transportSeconds'],2),
                     round(data['deviceWorkflowSeconds'],2),data['peakParallel'],
                     round(statistics.mean(x['actual'] for x in stages['送料']),2)])
    with output.open('w',encoding='utf-8-sig',newline='') as stream:
        w=csv.writer(stream)
        w.writerow(['策略','预测秒','末件上架秒','实际减预测秒','偏差占实际%','七台加工利用率%',
                    '移动秒含吊具回位','等待秒含设备动作','峰值并行','平均送料秒'])
        w.writerows(sorted(rows,key=lambda row:row[2]))

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('reports',nargs='+',type=Path)
    parser.add_argument('--output',type=Path,default=Path('ValidationReports/RouteDemo/comparison.csv'))
    args=parser.parse_args()
    args.output.parent.mkdir(parents=True,exist_ok=True)
    summarize(args.reports,args.output)
