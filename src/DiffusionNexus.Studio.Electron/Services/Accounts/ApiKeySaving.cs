using System.Security.Cryptography;

namespace DiffusionNexus.Studio.Electron.Services.Accounts;

/// <summary>What the pages that take a key say when it cannot be stored (Settings, and "Train at Civitai" since #182). No sentence holds the key.</summary>
public static class ApiKeySaving
{
    /// <summary>Why it did not work; null: it did.</summary>
    public static async Task<string?> TryAsync(Func<Task> save)
    {
        try
        {
            await save();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // The store's messages name the file, never the key.
            return $"The settings could not be saved: {ex.Message}";
        }
        catch (ArgumentException)
        {
            // ApiKeys refuses a text that cannot be a key; its message names no part of it.
            return ApiKeyCheck.NotAKeyText;
        }
        catch (CryptographicException)
        {
            // DPAPI refused to protect it. Its message is not shown: what Windows puts in it is not ours to show.
            return "The key could not be stored: Windows could not protect it.";
        }
    }
}
