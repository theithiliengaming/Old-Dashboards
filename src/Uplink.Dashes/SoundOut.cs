using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Uplink.Dashes;

/// <summary>
/// Plays an <see cref="EngineSound"/> through Windows' default output. Its own thread keeps four short buffers queued
/// (about 90 ms). On other systems <see cref="Start"/> does nothing and says so.
/// </summary>
public sealed class SoundOut : IDisposable
{
	private const int Frames = 1024, Count = 4;
	private readonly object _gate = new();
	private Thread? _thread;
	private volatile bool _stop;
	private volatile EngineSound? _sound;
	private float _level;
	private int _blocks;

	/// <summary>Why there's no sound, or null.</summary>
	public string? Problem { get; private set; }
	public bool Playing => _thread != null && Problem == null;
	/// <summary>Loudest sample just played, 0 to 1: for a level meter, so silence is never a mystery.</summary>
	public double Level => Volatile.Read(ref _level);
	/// <summary>Stretches handed to Windows so far. It only asks for more once it has played some.</summary>
	public int Blocks => Volatile.Read(ref _blocks);

	/// <summary>Starts playing, or swaps to another engine while playing.</summary>
	public void Start(EngineSound sound)
	{
		_sound = sound;
		lock (_gate)
		{
			if (_thread is { IsAlive: true }) return;
			Problem = null;
			if (!OperatingSystem.IsWindows()) { Problem = "Engine sound plays on Windows only"; return; }
			_stop = false;
			_thread = new Thread(Run) { IsBackground = true, Name = "Dash sound", Priority = ThreadPriority.AboveNormal };
			_thread.Start();
		}
	}

	public void Stop()
	{
		lock (_gate) { _stop = true; _thread?.Join(500); _thread = null; Volatile.Write(ref _level, 0f); }
	}

	public void Dispose() => Stop();

	[SupportedOSPlatform("windows")]
	private void Run()
	{
		IntPtr dev = IntPtr.Zero;
		var data = new IntPtr[Count];
		var heads = new IntPtr[Count];
		var pcm = new short[Frames * 2];
		int size = Marshal.SizeOf<WaveHeader>();
		using var ready = new AutoResetEvent(false);
		try
		{
			var f = new WaveFormat { Tag = 1, Channels = 2, Rate = EngineSound.Rate, BytesPerSecond = EngineSound.Rate * 4, Align = 4, Bits = 16 };
			int r = waveOutOpen(out dev, -1, ref f, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000);   // CALLBACK_EVENT
			if (r != 0) { dev = IntPtr.Zero; Problem = "Windows would not open the sound output (code " + r + ")"; return; }
			for (int i = 0; i < Count; i++)
			{
				data[i] = Marshal.AllocHGlobal(Frames * 4);
				heads[i] = Marshal.AllocHGlobal(size);
				Marshal.StructureToPtr(new WaveHeader { Data = data[i], Length = Frames * 4, Flags = 0 }, heads[i], false);
				waveOutPrepareHeader(dev, heads[i], size);
				Queue(i);
			}
			while (!_stop)
			{
				ready.WaitOne(200);
				for (int i = 0; i < Count && !_stop; i++)
					if ((Marshal.PtrToStructure<WaveHeader>(heads[i]).Flags & 1) != 0) Queue(i);    // WHDR_DONE
				if (Problem != null) return;
			}
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Problem = ex.Message; }
		finally
		{
			if (dev != IntPtr.Zero)
			{
				waveOutReset(dev);
				foreach (IntPtr h in heads) if (h != IntPtr.Zero) waveOutUnprepareHeader(dev, h, size);
				waveOutClose(dev);
			}
			foreach (IntPtr p in data) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
			foreach (IntPtr p in heads) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
			Volatile.Write(ref _level, 0f);
		}

		void Queue(int i)
		{
			Span<float> left = stackalloc float[Frames], right = stackalloc float[Frames];
			left.Clear(); right.Clear();
			_sound?.Fill(left, right);
			float top = 0;
			for (int k = 0; k < Frames; k++) { top = Math.Max(top, Math.Abs(left[k])); pcm[k * 2] = (short)(left[k] * 32767); pcm[k * 2 + 1] = (short)(right[k] * 32767); }
			Volatile.Write(ref _level, top);
			Marshal.Copy(pcm, 0, data[i], Frames * 2);
			int r = waveOutWrite(dev, heads[i], size);
			if (r == 0) Interlocked.Increment(ref _blocks);
			// A headset unplugged mid-drive lands here: stop, and the next Start opens the new default.
			if (r != 0) Problem = "The sound output went away (code " + r + ")";
		}
	}

	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	private struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short Align, Bits, Extra; }

	[StructLayout(LayoutKind.Sequential)]
	private struct WaveHeader { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }

	[DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr dev, int id, ref WaveFormat format, IntPtr callback, IntPtr instance, int flags);
	[DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr dev, IntPtr header, int size);
	[DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr dev, IntPtr header, int size);
	[DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr dev, IntPtr header, int size);
	[DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr dev);
	[DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr dev);
}
