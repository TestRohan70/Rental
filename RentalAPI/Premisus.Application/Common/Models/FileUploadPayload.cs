using System.IO;

namespace Premisus.Application.Common.Models;

public sealed record FileUploadPayload(
    Stream Content,
    string FileName,
    string ContentType,
    long Length);
