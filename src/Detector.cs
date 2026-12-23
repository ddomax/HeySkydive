using System;
using SherpaOnnx;

sealed class Detector : IDisposable {
    readonly KeywordSpotter model;
    OnlineStream stream;
    long streamSamples;
    int quietSamples;
    public Detector(float score, float threshold, int maxActivePaths=6){
        var c=new KeywordSpotterConfig();
        c.FeatConfig.SampleRate=16000;
        c.FeatConfig.FeatureDim=80;
        c.ModelConfig.Transducer.Encoder="model/encoder.onnx";
        c.ModelConfig.Transducer.Decoder="model/decoder.onnx";
        c.ModelConfig.Transducer.Joiner="model/joiner.onnx";
        c.ModelConfig.Tokens="model/tokens.txt";
        c.ModelConfig.NumThreads=1;
        c.ModelConfig.Provider="cpu";
        c.KeywordsFile="model/keywords.txt";
        c.KeywordsScore=score;
        c.KeywordsThreshold=threshold;
        c.MaxActivePaths=maxActivePaths;
        c.NumTrailingBlanks=1;
        model=new KeywordSpotter(c);
        Reset();
    }
    public void Reset(){
        if(stream!=null)stream.Dispose();
        stream=model.CreateStream();
        streamSamples=0;
        quietSamples=0;
    }
    public string Feed(float[] pcm){
        float peak=0;
        foreach(float sample in pcm)peak=Math.Max(peak,Math.Abs(sample));
        return Feed(pcm,peak);
    }
    public string Feed(float[] pcm,float peak){
        // Start a fresh stream between utterances after prolonged standby.
        // Keep the current frame, including the first sound after the pause.
        const int rate=16000;
        if(streamSamples>=60L*rate && quietSamples>=2*rate && peak>0.006f)Reset();
        quietSamples=peak<=0.006f?Math.Min(2*rate,quietSamples+pcm.Length):0;
        streamSamples+=pcm.Length;
        stream.AcceptWaveform(16000,pcm);
        while(model.IsReady(stream)){
            model.Decode(stream);
            var word=model.GetResult(stream).Keyword;
            if(!String.IsNullOrEmpty(word)){Reset();return word;}
        }
        return null;
    }
    public void Dispose(){stream.Dispose();model.Dispose();}
}
