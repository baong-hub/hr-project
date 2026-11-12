using HR.Application.Common.Models;
using HR.Application.Companies.Dtos;
using MediatR;

namespace HR.Application.Companies.Queries.GetCompanies;

/// <param name="Industry">Mã ngành chuẩn (/meta/industries) hoặc tên ngành.</param>
/// <param name="Province">Mã tỉnh chuẩn (/meta/provinces) hoặc tên tỉnh.</param>
public record GetCompaniesQuery(
    int Page = 1,
    int PageSize = 10,
    string? Search = null,
    string? Industry = null,
    string? Province = null
) : IRequest<PagedResult<CompanyDto>>;
