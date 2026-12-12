using System.Numerics;
using NUnit.Framework;

namespace SoulsFormats.Tests
{
    public class FlverVertexTests
    {
        [Test]
        public void PositionSetterInitializesAndReplacesFirstPosition()
        {
            var vertex = new FLVER.Vertex();

            // Initialize the primary value and preserve any additional position.
            vertex.Position = Vector3.One;
            Assert.That(vertex.Position, Is.EqualTo(Vector3.One));
            vertex.Positions.Add(Vector3.UnitZ);
            vertex.Position = Vector3.UnitX;

            Assert.That(vertex.Positions, Is.EqualTo(new[] { Vector3.UnitX, Vector3.UnitZ }));
        }

        [Test]
        public void NormalSetterInitializesAndReplacesFirstNormal()
        {
            var vertex = new FLVER.Vertex();

            // Initialize the primary value and preserve any additional normal.
            vertex.Normal = Vector3.One;
            Assert.That(vertex.Normal, Is.EqualTo(Vector3.One));
            vertex.Normals.Add(Vector3.UnitZ);
            vertex.Normal = Vector3.UnitY;

            Assert.That(vertex.Normals, Is.EqualTo(new[] { Vector3.UnitY, Vector3.UnitZ }));
        }

        [Test]
        public void NormalWSetterInitializesAndReplacesFirstNormalW()
        {
            var vertex = new FLVER.Vertex();

            // Initialize the primary value and preserve any additional normal W.
            vertex.NormalW = 1;
            Assert.That(vertex.NormalW, Is.EqualTo(1));
            vertex.NormalWs.Add(3);
            vertex.NormalW = 2;

            Assert.That(vertex.NormalWs, Is.EqualTo(new[] { 2, 3 }));
        }
    }
}
