using System;
using SherpaOnnx;

sealed class Detector : IDisposable {
    readonly KeywordSpotter model;
    OnlineStream stream;
    public Detector(float score, float threshold){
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
        c.MaxActivePaths=6;
        c.NumTrailingBlanks=1;
        model=new KeywordSpotter(c);
        Reset();
    }
    public void Reset(){
        if(stream!=null)stream.Dispose();
        stream=model.CreateStream();
    }
    public string Feed(float[] pcm){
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
