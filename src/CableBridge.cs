using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Buffers;
using System.Buffers.Binary;

namespace SoundSplitter;

// No recording is saved. The virtual render endpoint's shared-mode mix is
// forwarded in memory to a deliberately selected physical stereo output.
internal sealed class CableBridge : IDisposable
{
    readonly MMDeviceEnumerator enumerator = new();
    readonly MMDevice source, destination;
    WasapiLoopbackCapture? capture;
    WasapiOut? player;
    BufferedWaveProvider? buffer;
    volatile bool stopping;
    public volatile string? Error;
    public string SourceId {get;}
    public string DestinationId {get;}
    public CableBridge(string sourceId,string destinationId)
    {
        if(sourceId==destinationId)throw new ArgumentException("Audio-Rückkopplung verhindert.");
        SourceId=sourceId;DestinationId=destinationId;
        source=enumerator.GetDevice(sourceId);
        destination=enumerator.GetDevice(destinationId);
        try{
            if(IsCable(destination.FriendlyName))throw new ArgumentException("Bitte einen anderen Wiedergabeausgang auswählen.");
            capture=new WasapiLoopbackCapture(source);
            var format=capture.WaveFormat;
            int bits=format.BitsPerSample, channels=format.Channels;
            bool floating=format.Encoding==WaveFormatEncoding.IeeeFloat;
            if(channels<1 || (floating?bits!=32:format.Encoding!=WaveFormatEncoding.Pcm||bits is not (16 or 24 or 32)))
                throw new NotSupportedException("Nicht unterstütztes Cable-Audioformat: "+format);
            buffer=new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate,2)){
                BufferDuration=TimeSpan.FromMilliseconds(240),DiscardOnBufferOverflow=true,ReadFully=true};
            capture.DataAvailable+=(_,e)=>Forward(e,channels,bits,floating,format.BlockAlign);
            capture.RecordingStopped+=(_,e)=>{if(!stopping)Error=e.Exception?.Message??"Cable-Aufnahme gestoppt";};
            player=new WasapiOut(destination,AudioClientShareMode.Shared,false,55);
            player.PlaybackStopped+=(_,e)=>{if(!stopping)Error=e.Exception?.Message??"Ausgabe gestoppt";};
            player.Init(buffer);
            player.Play();capture.StartRecording();
        }catch{Dispose();throw;}
    }
    public static bool IsCable(string name)=>name.Contains("VB-Audio",StringComparison.OrdinalIgnoreCase) && name.Contains("CABLE",StringComparison.OrdinalIgnoreCase);
    void Forward(WaveInEventArgs e,int channels,int bits,bool floating,int align)
    {
        if(stopping||buffer==null)return;
        try{
            int frames=e.BytesRecorded/align;
            if(frames<=0)return;
            int size=frames*8;byte[] pooled=ArrayPool<byte>.Shared.Rent(size);
            try{
                int sampleBytes=bits/8;
                for(int i=0;i<frames;i++){
                    int offset=i*align;
                    float left=Decode(e.Buffer.AsSpan(offset,sampleBytes),bits,floating);
                    float right=channels==1?left:Decode(e.Buffer.AsSpan(offset+sampleBytes,sampleBytes),bits,floating);
                    BinaryPrimitives.WriteSingleLittleEndian(pooled.AsSpan(i*8,4),left);
                    BinaryPrimitives.WriteSingleLittleEndian(pooled.AsSpan(i*8+4,4),right);
                }
                buffer.AddSamples(pooled,0,size);
            }finally{ArrayPool<byte>.Shared.Return(pooled);}
        }catch(Exception ex){Error=ex.Message;}
    }
    static float Decode(ReadOnlySpan<byte> sample,int bits,bool floating)
    {
        if(floating){float v=BinaryPrimitives.ReadSingleLittleEndian(sample);return float.IsFinite(v)?Math.Clamp(v,-1,1):0;}
        if(bits==16)return BinaryPrimitives.ReadInt16LittleEndian(sample)/32768f;
        if(bits==32)return BinaryPrimitives.ReadInt32LittleEndian(sample)/2147483648f;
        int n=sample[0]|(sample[1]<<8)|(sample[2]<<16);if((n&0x800000)!=0)n|=unchecked((int)0xff000000);return n/8388608f;
    }
    public void Dispose()
    {
        if(stopping)return;stopping=true;
        try{capture?.StopRecording();}catch{}try{player?.Stop();}catch{}
        try{capture?.Dispose();}catch{}try{player?.Dispose();}catch{}
        source.Dispose();destination.Dispose();enumerator.Dispose();
    }
}
