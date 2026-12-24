using System;
using System.Security.Cryptography;
using System.Text;

namespace Uplink.Panel;

public static class ProtectedSecret
{
	private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("uplink-panel-settings-v1");

	public static string? LastFailure { get; private set; }

	public static bool IsProtected(string? stored)
	{
		if (stored != null && stored.Length > 0)
		{
			return stored.StartsWith("dpapi:", StringComparison.Ordinal);
		}
		return false;
	}

	public static string Protect(string? plain)
	{
		LastFailure = null;
		if (plain == null || plain.Length <= 0)
		{
			return "";
		}
		if (IsProtected(plain))
		{
			return plain;
		}
		try
		{
			byte[] inArray = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Purpose, DataProtectionScope.CurrentUser);
			return "dpapi:" + Convert.ToBase64String(inArray);
		}
		catch (Exception ex) when ((ex is CryptographicException || ex is PlatformNotSupportedException || ex is NotSupportedException) ? true : false)
		{
			LastFailure = "could not protect the stored key (" + ex.Message + "); it is saved in plain text";
			return plain;
		}
	}

	public static string Reveal(string? stored)
	{
		if (stored == null || stored.Length <= 0)
		{
			return "";
		}
		if (!IsProtected(stored))
		{
			return stored;
		}
		try
		{
			byte[] encryptedData = Convert.FromBase64String(stored.Substring("dpapi:".Length));
			return Encoding.UTF8.GetString(ProtectedData.Unprotect(encryptedData, Purpose, DataProtectionScope.CurrentUser));
		}
		catch (Exception ex) when ((ex is CryptographicException || ex is FormatException || ex is PlatformNotSupportedException || ex is NotSupportedException) ? true : false)
		{
			return "";
		}
	}
}
