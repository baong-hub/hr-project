using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Settings;
using HR.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Integrations;

/// <summary>
/// INTG-UT-020..030: ZaloZnsService — tắt dịch vụ, chuẩn hoá/kiểm tra số điện thoại, giả lập, gửi thật (HTTP giả lập), trạng thái.
/// </summary>
[Collection(nameof(ZaloZnsServiceTests))]   // _lastSentAt là static: không chạy song song với chính nó
public class ZaloZnsServiceTests
{
    private const string ValidPhone = "0912345678";

    private readonly FakeZaloHandler _handler = new();
    private readonly IIntegrationSettings _settings = Substitute.For<IIntegrationSettings>();
    private readonly Dictionary<string, string?> _config = new()
    {
        [SystemConfigKeys.ZaloEnabled] = "true",
        [SystemConfigKeys.ZaloSimulationMode] = "true",
    };

    public ZaloZnsServiceTests()
    {
        _settings.GetAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(_config.GetValueOrDefault(ci.ArgAt<string>(0))));
    }

    private ZaloZnsService CreateService() =>
        new(Substitute.For<IConfiguration>(), NullLogger<ZaloZnsService>.Instance, _settings, new HttpClient(_handler));

    private void UseLive(string token = "live-token-123")
    {
        _config[SystemConfigKeys.ZaloSimulationMode] = "false";
        _config[SystemConfigKeys.ZaloAccessToken] = token;
    }

    private Task<ZnsSendResult> Send(string phone) =>
        CreateService().SendTestZnsAsync(phone, "ZNS_INTERVIEW_INVITE_V1", new Dictionary<string, string> { ["candidate_name"] = "A" });

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    // INTG-UT-020
    [Fact]
    public async Task SendTestZns_DichVuBiTat_TraKetQuaDisabled()
    {
        _config[SystemConfigKeys.ZaloEnabled] = "false";

        var result = await Send(ValidPhone);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(-1);
        result.Mode.Should().Be("DISABLED");
        _handler.Requests.Should().BeEmpty();
    }

    // INTG-UT-021
    [Theory]
    [InlineData("+84 912 345 678")]
    [InlineData("0912.345.678")]
    [InlineData("0912-345-678")]
    [InlineData("84912345678")]
    public async Task SendTestZns_ChuanHoaSoDienThoai_VeDang84(string phone)
    {
        var result = await Send(phone);

        result.Success.Should().BeTrue();
        result.RecipientPhone.Should().Be("84912345678");
    }

    // INTG-UT-022
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SendTestZns_SoDienThoaiRong_TraLoi400(string phone)
    {
        var result = await Send(phone);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(400);
        result.Mode.Should().Be("ERROR");
        _handler.Requests.Should().BeEmpty();
    }

    // INTG-UT-023 (BUG-INTG-02)
    [Theory]
    [InlineData("abc")]
    [InlineData("123")]
    [InlineData("0912abc678")]
    public async Task SendTestZns_SoDienThoaiKhongHopLe_TraLoi400(string phone)
    {
        UseLive();   // cả chế độ thật cũng không được gọi Zalo với số sai
        var result = await Send(phone);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(400);
        result.Mode.Should().Be("ERROR");
        result.MessageId.Should().BeNull();
        _handler.Requests.Should().BeEmpty();
    }

    // INTG-UT-024
    [Fact]
    public async Task SendTestZns_CheDoGiaLap_TraMaTinNhanGiaLap()
    {
        var service = CreateService();
        var before = DateTime.Now.AddSeconds(-1);

        var result = await service.SendTestZnsAsync(ValidPhone, "ZNS_INTERVIEW_INVITE_V1", new Dictionary<string, string>());

        result.Success.Should().BeTrue();
        result.Mode.Should().Be("SIMULATION");
        result.MessageId.Should().StartWith("ZNS_SIM_");
        _handler.Requests.Should().BeEmpty();
        (await service.GetServiceStatusAsync()).LastSentAt.Should().NotBeNull().And.BeOnOrAfter(before);
    }

    // INTG-UT-025
    [Theory]
    [InlineData(null)]
    [InlineData("sandbox-abc")]
    public async Task SendTestZns_TokenRongHoacSandbox_ChuyenSangGiaLap(string? token)
    {
        _config[SystemConfigKeys.ZaloSimulationMode] = "false";
        _config[SystemConfigKeys.ZaloAccessToken] = token;

        var result = await Send(ValidPhone);

        result.Mode.Should().Be("SIMULATION");
        result.Success.Should().BeTrue();
        _handler.Requests.Should().BeEmpty();
    }

    // INTG-UT-026
    [Fact]
    public async Task SendTestZns_GuiThatThanhCong_TraMsgId()
    {
        UseLive();
        _handler.Respond = _ => Json("{\"error\":0,\"message\":\"Success\",\"data\":{\"msg_id\":\"m1\"}}");

        var result = await Send(ValidPhone);

        result.Success.Should().BeTrue();
        result.Mode.Should().Be("LIVE");
        result.MessageId.Should().Be("m1");
        var req = _handler.Requests.Should().ContainSingle().Subject;
        req.AccessToken.Should().Be("live-token-123");
        using var body = JsonDocument.Parse(req.Body);
        body.RootElement.GetProperty("phone").GetString().Should().Be("84912345678");
        body.RootElement.GetProperty("template_id").GetString().Should().Be("ZNS_INTERVIEW_INVITE_V1");
    }

    // INTG-UT-027
    [Fact]
    public async Task SendTestZns_ZaloTraMaLoi_TraKetQuaThatBai()
    {
        UseLive();
        _handler.Respond = _ => Json("{\"error\":-124,\"message\":\"Invalid token\"}");

        var result = await Send(ValidPhone);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(-124);
        result.ErrorMessage.Should().Be("Invalid token");
    }

    // INTG-UT-028
    [Fact]
    public async Task SendTestZns_LoiMang_KhongNemLoi()
    {
        UseLive();
        _handler.Respond = _ => throw new HttpRequestException("Mất mạng");

        var act = () => Send(ValidPhone);

        var result = (await act.Should().NotThrowAsync()).Subject;
        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(500);
        result.Mode.Should().Be("LIVE");
    }

    // INTG-UT-029
    [Fact]
    public async Task GetServiceStatus_ChuaCauHinh_TraGiaTriMacDinh()
    {
        _config.Clear();

        var status = await CreateService().GetServiceStatusAsync();

        status.IsEnabled.Should().BeTrue();
        status.IsSimulationMode.Should().BeTrue();
        status.AvailableTemplates.Select(t => t.TemplateId).Should()
            .Equal("ZNS_INTERVIEW_INVITE_V1", "ZNS_OFFER_ISSUED_V1", "ZNS_APPLICATION_STATUS_V1");
    }

    // INTG-UT-030
    [Fact]
    public async Task SendInterviewInvitationZns_DuThamSoTemplate()
    {
        UseLive();
        _handler.Respond = _ => Json("{\"error\":0,\"data\":{\"msg_id\":\"m2\"}}");

        var result = await CreateService().SendInterviewInvitationZnsAsync(
            ValidPhone, "Nguyễn Văn A", "Kỹ sư .NET", "Công ty A", new DateTime(2026, 12, 25, 9, 30, 0), "https://meet.example/abc");

        result.Success.Should().BeTrue();
        using var body = JsonDocument.Parse(_handler.Requests.Single().Body);
        var data = body.RootElement.GetProperty("template_data");
        data.EnumerateObject().Select(p => p.Name).Should()
            .BeEquivalentTo("candidate_name", "company_name", "job_title", "interview_time", "location_link");
        data.GetProperty("candidate_name").GetString().Should().Be("Nguyễn Văn A");
        data.GetProperty("interview_time").GetString().Should().Be("09:30 - 25/12/2026");
        data.GetProperty("location_link").GetString().Should().Be("https://meet.example/abc");
    }

    // ===================== Hỗ trợ =====================

    private sealed record CapturedRequest(string? AccessToken, string Body);

    private sealed class FakeZaloHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } =
            _ => throw new InvalidOperationException("Không được gọi HTTP trong ca này");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var token = request.Headers.TryGetValues("access_token", out var v) ? v.FirstOrDefault() : null;
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest(token, body));
            return Respond(request);
        }
    }
}
