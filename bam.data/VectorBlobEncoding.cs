using System.Buffers.Binary;

namespace Bam.Data
{
    /// <summary>
    /// Converts a <see cref="Vector"/> to and from the BLOB form a vector column stores on providers without a native
    /// vector type (SQLite, bam.data#6): each component as a little-endian IEEE 754 float32, in order, with no header.
    /// That is sqlite-vec's float32 vector layout, so data written here can later be read by sqlite-vec unchanged. The
    /// byte order is fixed rather than the host's, so a file moves between machines intact.
    /// </summary>
    public static class VectorBlobEncoding
    {
        /// <summary>
        /// The number of bytes each component takes.
        /// </summary>
        public const int BytesPerComponent = 4;

        /// <summary>
        /// Encodes the specified vector as a BLOB of <c>4 * Dimensions</c> bytes.
        /// </summary>
        /// <param name="vector">The vector to encode.</param>
        /// <returns>The encoded bytes.</returns>
        public static byte[] ToBlob(Vector vector)
        {
            ArgumentNullException.ThrowIfNull(vector);
            IReadOnlyList<float> values = vector.Values;
            byte[] blob = new byte[values.Count * BytesPerComponent];
            for (int i = 0; i < values.Count; i++)
            {
                BinaryPrimitives.WriteSingleLittleEndian(blob.AsSpan(i * BytesPerComponent, BytesPerComponent), values[i]);
            }
            return blob;
        }

        /// <summary>
        /// Decodes a BLOB written by <see cref="ToBlob(Vector)"/>.
        /// </summary>
        /// <param name="blob">The encoded bytes.</param>
        /// <returns>The decoded vector.</returns>
        /// <exception cref="ArgumentException">Thrown when the BLOB is empty or its length isn't a multiple of 4.</exception>
        public static Vector FromBlob(byte[] blob)
        {
            return new Vector(ReadComponents(blob));
        }

        /// <summary>
        /// Decodes a BLOB's components without building a <see cref="Vector"/>.
        /// </summary>
        /// <param name="blob">The encoded bytes.</param>
        /// <returns>The components, in order.</returns>
        /// <exception cref="ArgumentException">Thrown when the BLOB is empty or its length isn't a multiple of 4.</exception>
        public static float[] ReadComponents(byte[] blob)
        {
            ArgumentNullException.ThrowIfNull(blob);
            if (blob.Length == 0 || blob.Length % BytesPerComponent != 0)
            {
                throw new ArgumentException($"A vector BLOB's length must be a positive multiple of {BytesPerComponent} bytes; this one is {blob.Length}.", nameof(blob));
            }
            float[] components = new float[blob.Length / BytesPerComponent];
            for (int i = 0; i < components.Length; i++)
            {
                components[i] = BinaryPrimitives.ReadSingleLittleEndian(blob.AsSpan(i * BytesPerComponent, BytesPerComponent));
            }
            return components;
        }
    }
}
