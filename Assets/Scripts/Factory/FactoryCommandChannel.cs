using System;
using System.Collections.Generic;
using System.Linq;

public sealed class FactoryCommandChannel
{
    public sealed class Receipt
    {
        public long Number {get;internal set;}
        public string Command {get;internal set;}
        public string Source {get;internal set;}
        public string Subject {get;internal set;}
        public double SentAt {get;internal set;}
        public double EndedAt {get;internal set;}
        internal double Deadline;
        public bool Acknowledged {get;internal set;}
        public string Status=>!Accepted?"拒绝":!Finished?"待回读":Succeeded?"完成":Acknowledged?"已知悉":"失败";
        public bool Accepted {get;internal set;}
        public bool Finished {get;internal set;}
        public bool Succeeded {get;internal set;}
        public string Reason {get;internal set;}
    }

    readonly Action<string,string,string,string,bool> record;
    readonly Func<double> clock;
    readonly Func<string> guard;
    readonly Dictionary<long,Receipt> pending=new Dictionary<long,Receipt>();
    readonly List<Receipt> recent=new List<Receipt>();
    readonly List<Receipt> failures=new List<Receipt>();
    public IReadOnlyList<Receipt> Recent=>recent;
    public IReadOnlyList<Receipt> Failures=>failures;
    public int PendingCount=>pending.Count;
    public int FailedCount {get;private set;}
    public int CompletedCount {get;private set;}
    public int RejectedCount {get;private set;}
    public event Action<Receipt> ReadbackFailed;
    long nextNumber;
    public FactoryCommandChannel(Action<string,string,string,string,bool> record,Func<double> clock,Func<string> guard)
    {
        this.record=record;
        this.clock=clock;
        this.guard=guard;
    }

    public Receipt Submit(string command,string source,string subject,string rejection=null,double timeout=30)
    {
        rejection=guard()??rejection;
        double now=clock();
        var receipt=new Receipt{Number=++nextNumber,Command=command,Source=source,Subject=subject,
            SentAt=now,EndedAt=rejection==null?0:now,Deadline=now+timeout,
            Accepted=rejection==null,Finished=rejection!=null,Reason=rejection};
        if(receipt.Accepted)pending.Add(receipt.Number,receipt);
        else RejectedCount++;
        recent.Insert(0,receipt);
        if(recent.Count>64)recent.RemoveAt(recent.Count-1);
        Log(receipt,receipt.Accepted?"CommandAccepted":"CommandRejected",receipt.Accepted);
        return receipt;
    }

    public bool Complete(Receipt receipt,string error)
    {
        if(receipt==null || !pending.TryGetValue(receipt.Number,out var original) || original!=receipt)return false;
        pending.Remove(receipt.Number);
        receipt.EndedAt=clock();
        if(receipt.EndedAt>=receipt.Deadline)error="命令回读超时";
        error??=guard();
        receipt.Finished=true;
        receipt.Succeeded=error==null;
        receipt.Reason=error;
        Log(receipt,error==null?"CommandCompleted":"CommandFailed",receipt.Succeeded);
        if(error==null)CompletedCount++;
        else
        {
            FailedCount++;
            failures.Insert(0,receipt);
            ReadbackFailed?.Invoke(receipt);
        }
        return receipt.Succeeded;
    }

    internal void Tick()
    {
        foreach(var item in pending.Values)
            if(clock()>=item.Deadline)
            {
                foreach(var entry in pending.Values.ToArray())
                    if(clock()>=entry.Deadline)Complete(entry,"命令回读超时");
                return;
            }
    }

    internal void Abort(string reason)
    {
        foreach(var entry in pending.Values.ToArray())Complete(entry,reason);
    }

    public void Acknowledge(Receipt item,string source)
    {
        if(!failures.Remove(item))return;
        item.Acknowledged=true;
        record("CommandFailureAcknowledged",source,item.Subject,"#"+item.Number+" "+item.Command+" / "+item.Reason,true);
    }

    void Log(Receipt receipt,string eventType,bool accepted)
        => record(eventType,receipt.Source,receipt.Subject,"#"+receipt.Number+" "+receipt.Command
            +(receipt.Reason==null?"":" / "+receipt.Reason),accepted);
}
