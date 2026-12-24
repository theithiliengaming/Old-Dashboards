using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Proto = Sc.Game.Telemetry.V1;

namespace Uplink.Telemetry;

/// <summary>
/// Reads the Star Citizen game client's telemetry stream (gRPC, 127.0.0.1:2942, about 20 frames a second) with the
/// player's passphrase, and reconnects when the game restarts. Read only: this never triggers game actions.
/// Everything it receives stays on this PC - nothing here talks to Uplink Core.
/// </summary>
public sealed class GameTelemetryClient : IDisposable
{
	/// <summary>No frame for this long: shown as stale.</summary>
	public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(3);
	/// <summary>No frame for this long: the stream is dropped and opened again.</summary>
	public static readonly TimeSpan ReconnectAfter = TimeSpan.FromSeconds(10);

	private readonly object _gate = new();
	private CancellationTokenSource? _cts;
	private Task? _task;
	private TelemetrySnapshot? _latest;
	private Proto.TelemetryStreamResponse? _latestRaw;
	// The game sends a tracked contract's details only once per revision: keep the last ones.
	private (uint Revision, Proto.ContractDetails Details)? _contract;
	private long _lastFrameTicks;
	private int _generation;

	public TelemetryStatus Status { get; private set; } = TelemetryStatus.Off;
	/// <summary>More about the last failure (the game's message), or null.</summary>
	public string? Detail { get; private set; }
	public string Address { get; private set; } = TelemetryText.DefaultAddress;
	/// <summary>Frames received since the last start.</summary>
	public long Frames => Interlocked.Read(ref _frames);
	private long _frames;

	/// <summary>The latest frame, or null. Safe from any thread.</summary>
	public TelemetrySnapshot? Latest => Volatile.Read(ref _latest);

	/// <summary>Raised on a background thread for every frame.</summary>
	public event Action<TelemetrySnapshot>? Frame;
	/// <summary>Raised on a background thread for each event in a frame.</summary>
	public event Action<TelemetryEvent>? GameEvent;
	/// <summary>Raised on a background thread when <see cref="Status"/> changes.</summary>
	public event Action? StatusChanged;

	/// <summary>Connects (or reconnects) with this passphrase. Stops first if already running.</summary>
	public void Start(string address, string passphrase)
	{
		Stop();
		lock (_gate)
		{
			Address = address;
			_cts = new CancellationTokenSource();
			CancellationToken ct = _cts.Token;
			Interlocked.Exchange(ref _frames, 0);
			int gen = Interlocked.Increment(ref _generation);
			_task = Task.Run(() => Loop(gen, address, passphrase, ct), ct);
		}
	}

	public void Stop(TelemetryStatus now = TelemetryStatus.Off)
	{
		lock (_gate)
		{
			Interlocked.Increment(ref _generation);
			_cts?.Cancel();
			_cts?.Dispose();
			_cts = null;
			_task = null;
		}
		lock (_gate)
		{
			Volatile.Write(ref _latest, null);
			Volatile.Write(ref _latestRaw, null);
			Set(now, null);
		}
	}

	public void Dispose() => Stop();

	/// <summary>Every field in the latest frame as (path, text), in the game's field order: for the telemetry viewer.</summary>
	public IReadOnlyList<TelemetryField> LatestFields()
	{
		Proto.TelemetryStreamResponse? raw = Volatile.Read(ref _latestRaw);
		if (raw == null) return Array.Empty<TelemetryField>();
		var list = new List<TelemetryField>(TelemetryFields.Flatten(raw));
		if (raw.Actor?.State?.TrackedContract is { Details: null } tc && _contract is { } kept && kept.Revision == tc.Revision)
			TelemetryFields.Append(kept.Details, "actor.state.tracked_contract.details", list);
		return list;
	}

	/// <summary>Shows a made-up frame (no game needed): for the screenshots and to see what the panels look like.</summary>
	public void ShowSample()
	{
		Stop(TelemetryStatus.Sample);
		Proto.TelemetryStreamResponse frame = TelemetrySample.Frame();
		lock (_gate)
		{
			_contract = (frame.Actor.State.TrackedContract.Revision, frame.Actor.State.TrackedContract.Details);
			Volatile.Write(ref _latestRaw, frame);
			Volatile.Write(ref _latest, TelemetryMapper.Snapshot(frame, DateTime.UtcNow));
		}
	}

	private void Set(TelemetryStatus status, string? detail)
	{
		if (Status == status && Detail == detail) return;
		Status = status;
		Detail = detail;
		try { StatusChanged?.Invoke(); } catch { }
	}

	private async Task Loop(int gen, string address, string passphrase, CancellationToken ct)
	{
		int failures = 0;
		bool Mine() => !ct.IsCancellationRequested && Volatile.Read(ref _generation) == gen;
		void SetMine(TelemetryStatus st, string? d) { lock (_gate) if (Mine()) Set(st, d); }
		while (!ct.IsCancellationRequested)
		{
			if (Status is not (TelemetryStatus.GameNotRunning or TelemetryStatus.NoGamePassphrase or TelemetryStatus.Locked)) SetMine(TelemetryStatus.Connecting, null);
			TelemetryStatus failed;
			string? detail = null;
			using var stale = CancellationTokenSource.CreateLinkedTokenSource(ct);
			try
			{
				using var handler = new SocketsHttpHandler
				{
					ConnectTimeout = TimeSpan.FromSeconds(3),
					KeepAlivePingDelay = TimeSpan.FromSeconds(15),
					KeepAlivePingTimeout = TimeSpan.FromSeconds(5),
					UseProxy = false
				};
				using GrpcChannel channel = GrpcChannel.ForAddress("http://" + address, new GrpcChannelOptions { HttpHandler = handler, MaxReceiveMessageSize = 8 * 1024 * 1024 });
				var client = new Proto.GameTelemetryService.GameTelemetryServiceClient(channel);
				var headers = new Metadata { { "authorization", "Bearer " + passphrase } };
				using AsyncServerStreamingCall<Proto.TelemetryStreamResponse> call = client.TelemetryStream(new Proto.TelemetryStreamRequest(), headers, cancellationToken: stale.Token);
				Interlocked.Exchange(ref _lastFrameTicks, DateTime.UtcNow.Ticks);
				_ = Watch(stale, gen);
				while (await call.ResponseStream.MoveNext(stale.Token).ConfigureAwait(false))
				{
					Proto.TelemetryStreamResponse frame = call.ResponseStream.Current;
					if (!Mine()) return;
					DateTime now = DateTime.UtcNow;
					Interlocked.Exchange(ref _lastFrameTicks, now.Ticks);
					Interlocked.Increment(ref _frames);
					failures = 0;
					TelemetrySnapshot snap = TelemetryMapper.Snapshot(frame, now);
					lock (_gate)
					{
						if (!Mine()) return;
						if (frame.Actor?.State?.TrackedContract is not { } contract) _contract = null;
						else if (contract.Details != null) _contract = (contract.Revision, contract.Details);
						Volatile.Write(ref _latestRaw, frame);
						Volatile.Write(ref _latest, snap);
						Set(TelemetryStatus.Connected, null);
					}
					try { Frame?.Invoke(snap); } catch { }
					if (frame.Events is { } ev)
						foreach (Proto.GameEvent e in ev.Events)
							if (TelemetryMapper.Event(e.Type) is TelemetryEventKind k)
								try { GameEvent?.Invoke(new TelemetryEvent(k, now)); } catch { }
				}
				// The game ended the stream (it closed, or Game Telemetry was switched off).
				failed = TelemetryStatus.GameNotRunning;
				detail = "the game closed the stream";
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
			catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && ct.IsCancellationRequested) { return; }
			catch (RpcException ex) when (ex.StatusCode is StatusCode.Cancelled or StatusCode.DeadlineExceeded && stale.IsCancellationRequested)
			{
				failed = TelemetryStatus.Stale;
				detail = "no frames for " + ReconnectAfter.TotalSeconds + " s - reconnecting";
			}
			catch (OperationCanceledException)
			{
				failed = TelemetryStatus.Stale;
				detail = "no frames for " + ReconnectAfter.TotalSeconds + " s - reconnecting";
			}
			catch (RpcException ex)
			{
				failed = TelemetryFailure.Classify((int)ex.StatusCode, Unreachable(ex.Status.DebugException ?? ex.InnerException));
				detail = string.IsNullOrWhiteSpace(ex.Status.Detail) ? ex.StatusCode.ToString() : ex.Status.Detail;
			}
			catch (Exception ex) when (ex is HttpRequestException or SocketException or System.IO.IOException)
			{
				failed = TelemetryStatus.GameNotRunning;
				detail = ex.Message;
			}
			catch (Exception ex)
			{
				failed = TelemetryStatus.Error;
				detail = ex.GetType().Name + ": " + ex.Message;
			}
			if (!Mine()) return;
			failures++;
			lock (_gate)
			{
				if (!Mine()) return;
				Volatile.Write(ref _latest, null);
				Volatile.Write(ref _latestRaw, null);
				Set(failed, detail);
			}
			if (TelemetryFailure.RetryAfter(failed, failures) is not TimeSpan wait) return;
			try { await Task.Delay(wait, ct).ConfigureAwait(false); }
			catch (OperationCanceledException) { return; }
		}
	}

	/// <summary>Marks the stream stale after a few silent seconds, and drops it after more so the loop reconnects.</summary>
	private async Task Watch(CancellationTokenSource stream, int gen)
	{
		try
		{
			while (!stream.IsCancellationRequested)
			{
				await Task.Delay(500, stream.Token).ConfigureAwait(false);
				TimeSpan quiet = DateTime.UtcNow - new DateTime(Interlocked.Read(ref _lastFrameTicks), DateTimeKind.Utc);
				if (quiet > ReconnectAfter) { stream.Cancel(); return; }
				if (quiet > StaleAfter && Status == TelemetryStatus.Connected) lock (_gate) if (Volatile.Read(ref _generation) == gen) Set(TelemetryStatus.Stale, null);
			}
		}
		catch (OperationCanceledException) { }
		catch (ObjectDisposedException) { }
	}

	private static bool Unreachable(Exception? ex)
	{
		for (Exception? e = ex; e != null; e = e.InnerException)
			if (e is SocketException or HttpRequestException or TimeoutException or System.IO.IOException) return true;
		return false;
	}
}
