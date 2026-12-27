using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

using WitherTorch.Core.Utils;

namespace WitherTorch.Core.Software;

/// <summary>
/// 伺服器軟體的註冊工具，此類別是靜態類別
/// </summary>
public static class SoftwareRegister
{
    private static readonly Dictionary<Type, ISoftwareContext> _serverTypeDict = new();
    private static readonly Dictionary<string, ISoftwareContext> _softwareIdDict = new(StringComparer.OrdinalIgnoreCase);

    private static readonly object _syncLock = new();

    /// <summary>
    /// 已註冊的伺服器物件類別列表
    /// </summary>
    public static Type[] RegisteredServerTypes
    {
        get
        {
            lock (_syncLock)
                return _serverTypeDict.Keys.ToArray();
        }
    }
    /// <summary>
    /// 已註冊的伺服器軟體 ID 列表
    /// </summary>
    public static string[] RegisteredSoftwareIds
    {
        get
        {
            lock (_syncLock)
                return _softwareIdDict.Keys.ToArray();
        }
    }

    /// <summary>
    /// 註冊伺服器軟體
    /// </summary>
    /// <param name="software">與特定伺服器軟體相關聯的物件</param>
    public static bool TryRegisterServerSoftware(ISoftwareContext software)
        => TryRegisterServerSoftwareAsync(software).Result;

    /// <summary>
    /// 註冊伺服器軟體
    /// </summary>
    /// <param name="software">與特定伺服器軟體相關聯的物件</param>
    /// <remarks>備註: 此方法可能會因為伺服器軟體的初始化出現異常而拋出相對應之異常</remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<bool> TryRegisterServerSoftwareAsync(ISoftwareContext software)
    {
        Type serverType = software.GetServerType();
        if (serverType.IsAbstract || !typeof(Server).IsAssignableFrom(serverType))
            return false;
        string softwareId = software.GetSoftwareId();
        if (string.IsNullOrWhiteSpace(softwareId))
            return false;
        softwareId = NormalizeSoftwareId(softwareId);

        TimeSpan timeout = WTCore.RegisterSoftwareTimeout;

        bool result;

        if (timeout == Timeout.InfiniteTimeSpan)
            result = await NoTimeout(software);
        else
            result = await WithTimeout(software, timeout);

        if (!result)
            return false;

        Dictionary<Type, ISoftwareContext> serverTypeDict = _serverTypeDict;
        Dictionary<string, ISoftwareContext> softwareIdDict = _softwareIdDict;
        lock (_syncLock)
        {
            if (!serverTypeDict.TryAdd(serverType, software))
                return false;
            if (!softwareIdDict.TryAdd(softwareId, software))
                return false;
        }

        return true;

        static Task<bool> NoTimeout(ISoftwareContext factory)
            => factory.TryInitializeAsync(CancellationToken.None);

        static Task<bool> WithTimeout(ISoftwareContext factory, TimeSpan timeout)
            => TaskHelper.WaitForResultAsync(factory.TryInitializeAsync, timeout);
    }

    /// <summary>
    /// 取得與伺服器軟體 ID 對應的伺服器物件類型
    /// </summary>
    /// <param name="softwareId">伺服器軟體 ID</param>
    /// <returns>對應的伺服器類型，或是 <see langword="null"/></returns>
    public static Type? GetServerTypeFromSoftwareId(string? softwareId)
        => GetSoftwareContext(softwareId, throwExceptionIfNotRegistered: false)?.GetServerType();

    /// <summary>
    /// 取得與該伺服器物件類型相對應的伺服器軟體 ID
    /// </summary>
    /// <param name="serverType">伺服器物件的類型</param>
    /// <returns>對應的軟體 ID，或是 <see langword="null"/></returns>
    public static string? GetSoftwareIdFromServerType(Type? serverType)
        => GetSoftwareContext(serverType, throwExceptionIfNotRegistered: false)?.GetSoftwareId();

    /// <summary>
    /// 取得與軟體 ID 相對應的 <see cref="ISoftwareContext"/> 物件
    /// </summary>
    /// <param name="softwareId">伺服器軟體 ID</param>
    /// <param name="throwExceptionIfNotRegistered">是否在伺服器軟體 ID 符合格式但未註冊時擲回 <see cref="ServerSoftwareIsNotRegisteredException"/></param>
    /// <returns></returns>
    /// <exception cref="ServerSoftwareIsNotRegisteredException"></exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ISoftwareContext? GetSoftwareContext(string? softwareId, bool throwExceptionIfNotRegistered = false)
    {
        if (softwareId is null || string.IsNullOrWhiteSpace(softwareId))
            return null;
        softwareId = NormalizeSoftwareId(softwareId);

        Dictionary<string, ISoftwareContext> softwareIdDict = _softwareIdDict;
        ISoftwareContext? software;
        lock (_syncLock)
        {
            software = softwareIdDict.TryGetValue(softwareId, out ISoftwareContext? _factory) ? _factory : null;
        }
        if (software is null && throwExceptionIfNotRegistered)
            throw new ServerSoftwareIsNotRegisteredException(softwareId);
        return software;
    }

    /// <summary>
    /// 取得與該伺服器物件類型相對應的 <see cref="ISoftwareContext"/> 物件
    /// </summary>
    /// <param name="serverType">伺服器物件的類型</param>
    /// <param name="throwExceptionIfNotRegistered">是否在伺服器物件類型符合要求但未註冊時擲回 <see cref="ServerSoftwareIsNotRegisteredException"/></param>
    /// <returns></returns>
    /// <exception cref="ServerSoftwareIsNotRegisteredException"></exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ISoftwareContext? GetSoftwareContext(Type? serverType, bool throwExceptionIfNotRegistered = false)
    {
        if (serverType is null || serverType.IsAbstract || !typeof(Server).IsAssignableFrom(serverType))
            return null;
        Dictionary<Type, ISoftwareContext> serverTypeDict = _serverTypeDict;
        ISoftwareContext? software;
        lock (_syncLock)
        {
            software = serverTypeDict.TryGetValue(serverType, out ISoftwareContext? _factory) ? _factory : null;
        }
        if (software is null && throwExceptionIfNotRegistered)
            throw new ServerSoftwareIsNotRegisteredException(serverType);
        return software;
    }

    /// <summary>
    /// 將大小寫型態的軟體ID轉換成底線分隔型式
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static unsafe string NormalizeSoftwareId(string softwareId)
    {
        if (softwareId.Contains('_'))
            return softwareId;

        int length = softwareId.Length;
        if (length <= 0)
            return string.Empty;
        if (length == 1)
        {
            fixed (char* ptr = softwareId)
            {
                char c = *ptr;
                if (char.IsUpper(c))
                    return char.ToLower(c).ToString();
            }
            return softwareId;
        }
        else
        {
            bool startWithUpperCase;
            int upperCaseCount = 0;
            fixed (char* ptr = softwareId)
            {
                startWithUpperCase = char.IsUpper(*ptr);
                int i = 1;
                do
                {
                    char c = ptr[i];
                    if (char.IsUpper(c))
                        upperCaseCount++;
                } while (++i < length);
            }

            if (!startWithUpperCase && upperCaseCount <= 0)
                return softwareId;

            string result = new string(' ', softwareId.Length + upperCaseCount);
            fixed (char* ptr = result)
            {
                char* iterator = ptr;
                fixed (char* ptr2 = softwareId)
                {
                    char c = *ptr2;
                    *iterator++ = startWithUpperCase ? char.ToLower(c) : c;

                    int i = 1;
                    do
                    {
                        c = ptr2[i];
                        if (char.IsUpper(c))
                        {
                            *iterator++ = '_';
                            *iterator++ = char.ToLower(c);
                        }
                        else
                            *iterator++ = c;
                    } while (++i < length);
                }
            }

            return result;
        }
    }
}
