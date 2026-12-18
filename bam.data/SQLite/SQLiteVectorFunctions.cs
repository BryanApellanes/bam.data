using System.Data.SQLite;

namespace Bam.Data
{
    /// <summary>
    /// The managed SQL functions SQLite ranks vector columns with (bam.data#6): <c>vec_distance_cosine(a, b)</c> and
    /// <c>vec_distance_l2(a, b)</c>, over BLOBs in <see cref="VectorBlobEncoding"/>'s layout. The names, the layout and the
    /// NULL behaviour match sqlite-vec's, so loading that extension later changes no SQL and no stored data.
    /// <para>
    /// Registration is process-wide and applies to every connection opened after it, including connections opened
    /// outside bam.data. <see cref="SQLiteDatabase"/> registers them before its first connection; call
    /// <see cref="EnsureRegistered"/> yourself only if you open SQLite connections before any <see cref="SQLiteDatabase"/>
    /// exists. No extension loading is involved, so SQL text can't use these functions to load a library.
    /// </para>
    /// </summary>
    public static class SQLiteVectorFunctions
    {
        /// <summary>
        /// The SQL name of the cosine distance function.
        /// </summary>
        public const string CosineFunctionName = "vec_distance_cosine";

        /// <summary>
        /// The SQL name of the Euclidean (L2) distance function.
        /// </summary>
        public const string L2FunctionName = "vec_distance_l2";

        private static readonly object _registrationLock = new object();
        private static bool _registered;

        /// <summary>
        /// Registers both functions once per process. Safe to call any number of times, from any thread.
        /// </summary>
        public static void EnsureRegistered()
        {
            lock (_registrationLock)
            {
                if (_registered)
                {
                    return;
                }
                SQLiteFunction.RegisterFunction(typeof(CosineDistanceFunction));
                SQLiteFunction.RegisterFunction(typeof(L2DistanceFunction));
                _registered = true;
            }
        }

        /// <summary>
        /// Gets the SQL function name for the specified distance.
        /// </summary>
        /// <param name="distance">The distance semantics.</param>
        /// <returns>The function name.</returns>
        /// <exception cref="NotSupportedException">Thrown for <see cref="VectorDistance.InnerProduct"/>, which SQLite doesn't rank by (bam.data#6).</exception>
        public static string FunctionNameFor(VectorDistance distance)
        {
            switch (distance)
            {
                case VectorDistance.Cosine:
                    return CosineFunctionName;
                case VectorDistance.Euclidean:
                    return L2FunctionName;
                default:
                    throw new NotSupportedException($"SQLite vector ordering supports {nameof(VectorDistance.Cosine)} and {nameof(VectorDistance.Euclidean)}, not {distance}.");
            }
        }

        /// <summary>
        /// The cosine distance (1 - cosine similarity) between two encoded vectors, or null when either is null or
        /// either has zero magnitude.
        /// </summary>
        /// <param name="left">An encoded vector, or null.</param>
        /// <param name="right">An encoded vector, or null.</param>
        /// <returns>The distance, or null.</returns>
        /// <exception cref="ArgumentException">Thrown when a BLOB is malformed or the two widths differ.</exception>
        public static double? CosineDistance(byte[]? left, byte[]? right)
        {
            if (!TryReadPair(left, right, out float[] a, out float[] b))
            {
                return null;
            }
            double dot = 0, leftSquares = 0, rightSquares = 0;
            for (int i = 0; i < a.Length; i++)
            {
                dot += (double)a[i] * b[i];
                leftSquares += (double)a[i] * a[i];
                rightSquares += (double)b[i] * b[i];
            }
            if (leftSquares == 0 || rightSquares == 0)
            {
                return null;
            }
            return 1d - dot / (Math.Sqrt(leftSquares) * Math.Sqrt(rightSquares));
        }

        /// <summary>
        /// The Euclidean (L2) distance between two encoded vectors, or null when either is null.
        /// </summary>
        /// <param name="left">An encoded vector, or null.</param>
        /// <param name="right">An encoded vector, or null.</param>
        /// <returns>The distance, or null.</returns>
        /// <exception cref="ArgumentException">Thrown when a BLOB is malformed or the two widths differ.</exception>
        public static double? L2Distance(byte[]? left, byte[]? right)
        {
            if (!TryReadPair(left, right, out float[] a, out float[] b))
            {
                return null;
            }
            double sum = 0;
            for (int i = 0; i < a.Length; i++)
            {
                double difference = (double)a[i] - b[i];
                sum += difference * difference;
            }
            return Math.Sqrt(sum);
        }

        private static bool TryReadPair(byte[]? left, byte[]? right, out float[] a, out float[] b)
        {
            a = Array.Empty<float>();
            b = Array.Empty<float>();
            if (left == null || right == null)
            {
                return false;
            }
            if (left.Length != right.Length)
            {
                throw new ArgumentException($"Vector widths differ: {left.Length / VectorBlobEncoding.BytesPerComponent} and {right.Length / VectorBlobEncoding.BytesPerComponent} dimensions ({left.Length} and {right.Length} bytes).");
            }
            a = VectorBlobEncoding.ReadComponents(left);
            b = VectorBlobEncoding.ReadComponents(right);
            return true;
        }

        private static byte[]? AsBlob(object? argument, string functionName)
        {
            if (argument == null || argument is DBNull)
            {
                return null;
            }
            if (argument is byte[] blob)
            {
                return blob;
            }
            throw new ArgumentException($"{functionName} takes vector BLOBs; got {argument.GetType().Name}.");
        }

        /// <summary>
        /// Adapts a distance to System.Data.SQLite's scalar-function contract. A failure is returned as the
        /// <see cref="Exception"/>, which System.Data.SQLite raises as a SQL error carrying its message; a thrown
        /// exception would be swallowed and read as NULL.
        /// </summary>
        private static object Invoke(object[] args, string functionName, Func<byte[]?, byte[]?, double?> distance)
        {
            try
            {
                double? result = distance(AsBlob(args[0], functionName), AsBlob(args[1], functionName));
                return result.HasValue ? result.Value : DBNull.Value;
            }
            catch (ArgumentException ex)
            {
                return new ArgumentException($"{functionName}: {ex.Message}", ex);
            }
        }

        [SQLiteFunction(Name = CosineFunctionName, Arguments = 2, FuncType = FunctionType.Scalar)]
        private sealed class CosineDistanceFunction : SQLiteFunction
        {
            public override object Invoke(object[] args) => SQLiteVectorFunctions.Invoke(args, CosineFunctionName, CosineDistance);
        }

        [SQLiteFunction(Name = L2FunctionName, Arguments = 2, FuncType = FunctionType.Scalar)]
        private sealed class L2DistanceFunction : SQLiteFunction
        {
            public override object Invoke(object[] args) => SQLiteVectorFunctions.Invoke(args, L2FunctionName, L2Distance);
        }
    }
}
