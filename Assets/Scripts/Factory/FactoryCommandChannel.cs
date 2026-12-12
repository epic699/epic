using System;

public sealed class FactoryCommandChannel
{
    public sealed class Receipt
    {
        internal long Number;
        internal string Command,Source,Subject;
        public bool Accepted {get;internal set;}
        public bool Finished {get;internal set;}
        public bool Succeeded {get;internal set;}
        public string Reason {get;internal set;}
    }

    readonly Action<string,string,string,string,bool> record;
    long nextNumber;
    public FactoryCommandChannel(Action<string,string,string,string,bool> record) => this.record=record;

    public Receipt Submit(string command,string source,string subject,string rejection=null)
    {
        var receipt=new Receipt{Number=++nextNumber,Command=command,Source=source,Subject=subject,
            Accepted=rejection==null,Finished=rejection!=null,Reason=rejection};
        Log(receipt,receipt.Accepted?"CommandAccepted":"CommandRejected",receipt.Accepted);
        return receipt;
    }

    public bool Complete(Receipt receipt,string error=null)
    {
        if(receipt==null || !receipt.Accepted || receipt.Finished)return false;
        receipt.Finished=true;
        receipt.Succeeded=error==null;
        receipt.Reason=error;
        Log(receipt,error==null?"CommandCompleted":"CommandFailed",receipt.Succeeded);
        return receipt.Succeeded;
    }

    void Log(Receipt receipt,string eventType,bool accepted)
        => record(eventType,receipt.Source,receipt.Subject,"#"+receipt.Number+" "+receipt.Command
            +(receipt.Reason==null?"":" / "+receipt.Reason),accepted);
}
