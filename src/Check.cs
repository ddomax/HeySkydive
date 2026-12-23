using NAudio.Wave;
using System;
using System.IO;
class Test {
 static void Main(string[] args){
 using(var k=new Detector(float.Parse(args[0]),float.Parse(args[1]))){
 foreach(var p in Directory.GetFiles(args[2],"*.wav")){
 using(var r=new WaveFileReader(p)){
 if(r.WaveFormat.SampleRate!=16000 ||r.WaveFormat.BitsPerSample!=16||r.WaveFormat.Channels!=1)throw new Exception(r.WaveFormat.ToString());
 k.Reset();var b=new byte[2560];string word=null;
 for(int n=0;n<r.Length+16000;n+=b.Length){
 Array.Clear(b,0,b.Length);r.Read(b,0,b.Length);
 var x=new float[b.Length/2];for(int i=0;i<x.Length;i++)x[i]=BitConverter.ToInt16(b,i*2)/32768f;
 word=k.Feed(x);if(word!=null)break;
 }
 if(word!=null)Console.Write(Path.GetFileNameWithoutExtension(p)+":"+word+" ");
 }}Console.WriteLine();
 }
 }
}
