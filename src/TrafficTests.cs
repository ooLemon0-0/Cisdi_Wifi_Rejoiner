using System;
using System.Collections.Generic;
using OfficeWifi;
using J=System.Collections.Generic.Dictionary<string,object>;

public static class TrafficTests {
    public static J Row(string id,string host,long down,long up,string sniff="",string start=""){
        return new J{{"metadata",new J{{"host",host},{"sniffHost",sniff}}},{"id",id},
          {"download",down},{"upload",up},{"start",start},{"chains",new object[]{"DIRECT"}}};
    }
    public static J Frame(params object[] rows){return new J{{"connections",rows}};}
    public static void Run(Action<string,bool> ok){
        ok("chatgpt and API hostnames",OpenAiTraffic.Matches("chatgpt.com")&&OpenAiTraffic.Matches("Ws.ChatGPT.Com.")&&OpenAiTraffic.Matches("API.openai.com:443")&&OpenAiTraffic.Matches("openai.com"));
        ok("first party files and static content",OpenAiTraffic.Matches("files.oaiusercontent.com")&&OpenAiTraffic.Matches("cdn.oaistatic.com")&&OpenAiTraffic.Matches("oaistatsig.com"));
        ok("domain boundaries and unrelated CDNs",!OpenAiTraffic.Matches("notopenai.com")&&!OpenAiTraffic.Matches("mychatgpt.com")&&!OpenAiTraffic.Matches("api.openai.com.invalid")&&!OpenAiTraffic.Matches("example.azureedge.net")&&!OpenAiTraffic.Matches("abc.com/chatgpt.com")&&!OpenAiTraffic.Matches("abc@openai.com"));
        ok("malformed and IP inputs",!OpenAiTraffic.Matches(null)&&!OpenAiTraffic.Matches("1.2.3.4")&&!OpenAiTraffic.Matches("chatgpt.com:0")&&!OpenAiTraffic.Matches("chatgpt.com:123x")&&!OpenAiTraffic.Matches(".openai.com"));
        var now=DateTimeOffset.UtcNow;
        var m=new OpenAiTraffic();
        m.Read(Frame(Row("1","chatgpt.com",41000000,1350000,"ws.chatgpt.com"),Row("2","",400,75,"api.openai.com"),Row("3","other.example",99999,802)),1,now);
        ok("first measurement establishes a baseline without a spike",m.Count==2&&!m.HaveRate&&m.Downloaded==0);
        m.Read(Frame(Row("2","",900,275,"api.openai.com"),Row("3","other.example",90000000,50000000),Row("1","chatgpt.com",41000500,1350050),Row("1","chatgpt.com",41000500,1350050)),3,now.AddSeconds(2));
        ok("deltas use elapsed time, not order; matching host and sniffHost count once",m.HaveRate&&m.Count==2&&m.Rx==4&&m.Tx==1&&m.Downloaded==1000&&m.Uploaded==250);
        m.Read(Frame(Row("2","api.openai.com",80,3),Row("4","chatgpt.com",350,50,"",now.AddSeconds(2.7).ToString("o")),Row("5","chatgpt.com",1500000,200000,"",now.AddHours(-1).ToString("o"))),4,now.AddSeconds(3));
        ok("handle disappearing, restarting and late identified connections",Math.Abs(m.Rx-2.8)<.0001&&Math.Abs(m.Tx-0.4)<.0001&&m.Count==3);
        m.Read(Frame(),5,now.AddSeconds(4));
        ok("no negative deltas on close and preserve minute totals",m.Count==0&&m.Rx==0&&m.Tx==0&&m.Downloaded==1350);
        m.Read(Frame(Row("q","chatgpt.com",250,500,"",now.AddSeconds(4.1).ToString("o"))),6,now.AddSeconds(5));
        ok("new connection from an empty snapshot counted once",m.Count==1&&m.Rx==2&&m.Tx==4);
        m.Read(Frame(Row("q","chatgpt.com",90000,70000)),15,now.AddSeconds(14));
        ok("sleep gap resets stale data",!m.HaveRate&&m.Downloaded==0&&m.Uploaded==0);
        m.Read(Frame(Row("q","",90000,70000)),16,now.AddSeconds(15));
        ok("no host metadata means unavailable",!m.HaveRate&&m.NoHost);
        m.Read(Frame(Row("ip","192.0.2.1",123,987)),16.5,now.AddSeconds(15.5));
        ok("IP-only flows are not claimed as known",m.NoHost&&!m.HaveRate);
        m.Read(new J{{"connections",null}},17,now.AddSeconds(16));
        ok("empty valid list distinct from missing host",!m.NoHost&&m.Count==0);
        bool fault=false;
        try{m.Read(new J(),18,now.AddSeconds(17));}catch(Offline){fault=true;}
        ok("malformed response clears stale rates",fault&&!m.Started);
        for(int i=0;i<90;i++){
            m.Read(Frame(Row("big","openai.com",5000000000L+1000*i,9000000000L+100*i)),i,now.AddSeconds(i));
        }
        ok("rolling 60 seconds and 64 bit byte counters",m.Samples.Count==60&&m.Downloaded==60000&&m.Uploaded==6000&&m.Rx==8);
        m.Clear();
        ok("network change clears baseline, counts, chart and amounts",m.Samples.Count==0&&m.Count==0&&!m.Started&&m.Uploaded==0);
        var oldLayout=Store.Codec().Deserialize<Layout>("{\"Mini\":true,\"Pin\":false}");
        oldLayout.Main="345,765";bool before=!oldLayout.OpenAiView;oldLayout.OpenAiView=true;
        var saved=Store.Codec().Deserialize<Layout>(Store.Codec().Serialize(oldLayout));
        ok("old layouts default to Wi-Fi; toggle persists with view and position",before&&saved.OpenAiView&&saved.Main=="345,765"&&saved.Mini&&!saved.Pin);
    }
}
