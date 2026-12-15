//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
namespace DivisionEngine
{
    /// <summary>
    /// Represents the result of compiling a C# shader to HLSL
    /// </summary>
    public class HLSLTranslationResult
    {
        /// <summary>
        /// Was the shader compilation a success or failure?
        /// </summary>
        public bool IsSuccess { get; }

        /// <summary>
        /// Compiled HLSL code if success.
        /// </summary>
        public string? HLSLCode { get; }

        /// <summary>
        /// Error message if failure to compile.
        /// </summary>
        public string? ErrorMessage { get; }

        /// <summary>
        /// Name of each translated shader kernel.
        /// </summary>
        public List<string> KernelNames { get; }

        /// <summary>
        /// Name of the containing shader type.
        /// </summary>
        public string ShaderTypeName { get; }

        /// <summary>
        /// True when the HLSL came from a descriptor baked at build time rather than
        /// from the runtime translator. Layouts come from that descriptor only in this
        /// case; a runtime translation (hot reload, forced fallback) must use the
        /// reflection-based layouts instead.
        /// </summary>
        public bool UsedGeneratedDescriptor { get; }

        /// <summary>
        /// True when the translated struct is a work graph (node shaders compiled as a
        /// DXIL library instead of a single compute kernel).
        /// </summary>
        public bool IsWorkGraph { get; }

        private HLSLTranslationResult(bool success, string? hlslCode, string? errorMessage,
                                   List<string> kernelNames, string shaderTypeName,
                                   bool usedGeneratedDescriptor, bool isWorkGraph)
        {
            IsSuccess = success;
            HLSLCode = hlslCode;
            ErrorMessage = errorMessage;
            KernelNames = kernelNames ?? [];
            ShaderTypeName = shaderTypeName;
            UsedGeneratedDescriptor = usedGeneratedDescriptor;
            IsWorkGraph = isWorkGraph;
        }

        /// <summary>
        /// Create a successful compilation result.
        /// </summary>
        /// <param name="hlslCode">Compiled HLSL code</param>
        /// <param name="kernelNames">Name of each translated kernel</param>
        /// <param name="shaderTypeName">Shader type name</param>
        /// <param name="usedGeneratedDescriptor">
        /// True when the HLSL came from a build-time descriptor.
        /// </param>
        /// <param name="isWorkGraph">True when the shader is a work graph.</param>
        /// <returns>Compilation result container</returns>
        public static HLSLTranslationResult Success(
            string hlslCode,
            List<string> kernelNames,
            string shaderTypeName,
            bool usedGeneratedDescriptor = false,
            bool isWorkGraph = false) =>
            new HLSLTranslationResult(true, hlslCode, null, kernelNames, shaderTypeName, usedGeneratedDescriptor, isWorkGraph);

        /// <summary>
        /// Create a failed compilation result.
        /// </summary>
        /// <param name="errorMessage">Error message for compilation failure</param>
        /// <param name="shaderTypeName">Shader type name if available</param>
        /// <returns>Compilation result container</returns>
        public static HLSLTranslationResult Failure(string errorMessage, string shaderTypeName = "Unknown") =>
            new HLSLTranslationResult(false, null, errorMessage, [], shaderTypeName, false, false);

        /// <summary>
        /// Compilation result string.
        /// </summary>
        /// <returns>Compiled result string if success, error message if failure</returns>
        public override string ToString()
        {
            if (IsSuccess) return $"Compilation successful. HLSL size: {HLSLCode?.Length ?? 0} characters";
            else return $"Compilation failed: {ErrorMessage}";
        }
    }
}
