using System.Collections.Concurrent;

namespace CARPINTEC_App.Services
{
    /// <summary>
    /// Servicio Singleton de seguridad transaccional:
    /// 1. Revoca tokens JWT (por JTI) al cerrar sesión para impedir reutilización.
    /// 2. Garantiza idempotencia y bloqueo atómico en pedidos y pagos para evitar duplicados o cobros repetidos.
    /// </summary>
    public class SecurityGuardService
    {
        private readonly ConcurrentDictionary<string, DateTimeOffset> _revokedTokens = new();
        private readonly ConcurrentDictionary<string, DateTimeOffset> _activeLocks = new();
        private readonly ConcurrentDictionary<string, CachedOperationResult> _completedOperations = new();

        public sealed class CachedOperationResult
        {
            public DateTimeOffset ExpiresAt { get; init; }
            public object Payload { get; init; } = null!;
        }

        // =====================================================
        // 1. REVOCACIÓN DE TOKENS JWT (CIERRE DE SESIÓN)
        // =====================================================

        public void RevokeToken(string? jti, DateTimeOffset expiresAt)
        {
            if (string.IsNullOrWhiteSpace(jti)) return;

            CleanupExpired();
            _revokedTokens[jti] = expiresAt > DateTimeOffset.UtcNow
                ? expiresAt
                : DateTimeOffset.UtcNow.AddHours(2);
        }

        public bool IsTokenRevoked(string? jti)
        {
            if (string.IsNullOrWhiteSpace(jti)) return false;

            if (_revokedTokens.TryGetValue(jti, out var exp))
            {
                if (exp > DateTimeOffset.UtcNow)
                {
                    return true;
                }
                _revokedTokens.TryRemove(jti, out _);
            }

            return false;
        }

        // =====================================================
        // 2. BLOQUEO ATÓMICO E IDEMPOTENCIA (PEDIDOS Y PAGOS)
        // =====================================================

        /// <summary>
        /// Intenta adquirir un bloqueo exclusivo temporal sobre una clave de operación o recurso.
        /// Retorna false si otra solicitud idéntica está en curso.
        /// </summary>
        public bool TryAcquireLock(string key, int secondsTimeout = 30)
        {
            if (string.IsNullOrWhiteSpace(key)) return true;

            CleanupExpired();
            var now = DateTimeOffset.UtcNow;
            var expiry = now.AddSeconds(secondsTimeout);

            while (true)
            {
                if (_activeLocks.TryAdd(key, expiry))
                {
                    return true;
                }

                if (_activeLocks.TryGetValue(key, out var existingExpiry))
                {
                    if (existingExpiry <= now)
                    {
                        if (_activeLocks.TryUpdate(key, expiry, existingExpiry))
                        {
                            return true;
                        }
                        continue;
                    }
                }

                return false;
            }
        }

        public void ReleaseLock(string key)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                _activeLocks.TryRemove(key, out _);
            }
        }

        public void SaveCompletedOperation(string? operationToken, object payload, int minutesToKeep = 15)
        {
            if (string.IsNullOrWhiteSpace(operationToken) || payload == null) return;

            _completedOperations[operationToken.Trim()] = new CachedOperationResult
            {
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(minutesToKeep),
                Payload = payload
            };
        }

        public bool TryGetCompletedOperation(string? operationToken, out object? payload)
        {
            payload = null;
            if (string.IsNullOrWhiteSpace(operationToken)) return false;

            if (_completedOperations.TryGetValue(operationToken.Trim(), out var entry))
            {
                if (entry.ExpiresAt > DateTimeOffset.UtcNow)
                {
                    payload = entry.Payload;
                    return true;
                }
                _completedOperations.TryRemove(operationToken.Trim(), out _);
            }

            return false;
        }

        private void CleanupExpired()
        {
            var now = DateTimeOffset.UtcNow;

            foreach (var item in _revokedTokens)
            {
                if (item.Value <= now) _revokedTokens.TryRemove(item.Key, out _);
            }

            foreach (var item in _activeLocks)
            {
                if (item.Value <= now) _activeLocks.TryRemove(item.Key, out _);
            }

            foreach (var item in _completedOperations)
            {
                if (item.Value.ExpiresAt <= now) _completedOperations.TryRemove(item.Key, out _);
            }
        }
    }
}
