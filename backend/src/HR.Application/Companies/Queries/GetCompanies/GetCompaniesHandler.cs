using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Models;
using HR.Application.Common.Interfaces;
using HR.Application.Companies.Dtos;
using HR.Domain.Enums;
using HR.Domain.Reference;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Companies.Queries.GetCompanies;

public class GetCompaniesHandler : IRequestHandler<GetCompaniesQuery, PagedResult<CompanyDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public GetCompaniesHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<PagedResult<CompanyDto>> Handle(GetCompaniesQuery request, CancellationToken cancellationToken)
    {
        var query = _context.Companies.AsNoTracking();

        // Trả về tất cả các doanh nghiệp đã đăng ký đang hoạt động (không bị từ chối hoặc đình chỉ)
        query = query.Where(c => c.VerificationStatus != CompanyVerificationStatus.REJECTED 
                              && c.VerificationStatus != CompanyVerificationStatus.SUSPENDED);

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            // Collation utf8mb4_0900_ai_ci: không phân biệt hoa thường / dấu
            var search = request.Search.Trim().ToLower();
            query = query.Where(c => c.Name.ToLower().Contains(search) || (c.Description != null && c.Description.ToLower().Contains(search)));
        }

        var hasIndustry = !string.IsNullOrWhiteSpace(request.Industry);
        var hasProvince = !string.IsNullOrWhiteSpace(request.Province);

        int total;
        List<HR.Domain.Entities.Company> items;
        if (!hasIndustry && !hasProvince)
        {
            total = await query.CountAsync(cancellationToken);
            items = await query
                .OrderByDescending(c => c.CreatedAt)
                .ThenByDescending(c => c.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
        }
        else
        {
            // Ngành / địa chỉ là văn bản tự do (mã ngành, mã tỉnh trong DB chưa chuẩn): lọc trên bộ cột nhẹ trong bộ nhớ
            // theo đúng mã chuẩn của /meta, rồi mới phân trang để tổng số và trang khớp kết quả lọc
            var categoryCode = CompanyFilterMatcher.ResolveCategoryCode(request.Industry);
            var industryText = hasIndustry ? AdministrativeReference.Normalize(request.Industry) : string.Empty;
            var provinceCode = CompanyFilterMatcher.ResolveProvinceCode(request.Province);

            var light = await query
                .OrderByDescending(c => c.CreatedAt)
                .ThenByDescending(c => c.Id)
                .Select(c => new { c.Id, c.Industry, c.IndustryCode, c.Address, c.AddressList, c.ProvinceCode })
                .ToListAsync(cancellationToken);

            var matchedIds = light
                .Where(c => !hasIndustry || (categoryCode != null
                    ? CompanyFilterMatcher.MatchesCategory(categoryCode, c.Industry, c.IndustryCode)
                    : AdministrativeReference.Normalize(c.Industry).Contains(industryText)))
                .Where(c => !hasProvince || (provinceCode != null
                    && CompanyFilterMatcher.MatchesProvince(provinceCode, c.ProvinceCode, c.Address, c.AddressList)))
                .Select(c => c.Id)
                .ToList();

            total = matchedIds.Count;
            var pageIds = matchedIds.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            items = pageIds.Count == 0
                ? new List<HR.Domain.Entities.Company>()
                : (await _context.Companies.AsNoTracking().Where(c => pageIds.Contains(c.Id)).ToListAsync(cancellationToken))
                    .OrderBy(c => pageIds.IndexOf(c.Id))
                    .ToList();
        }

        var userId = _currentUserService.UserId;
        var companyDtos = new List<CompanyDto>();

        foreach (var company in items)
        {
            var followersCount = await _context.CandidateFollows
                .AsNoTracking()
                .CountAsync(cf => cf.CompanyId == company.Id, cancellationToken);

            bool? isFollowing = null;
            if (userId != 0)
            {
                isFollowing = await _context.CandidateFollows
                    .AsNoTracking()
                    .AnyAsync(cf => cf.CandidateId == userId && cf.CompanyId == company.Id, cancellationToken);
            }

            companyDtos.Add(new CompanyDto(
                company.Id,
                company.Name,
                company.LogoUrl,
                company.BannerUrl,
                company.TaxCode,
                company.Website,
                company.Industry,
                company.SizeRange,
                company.FoundedYear,
                company.Address,
                company.Description,
                company.Benefits,
                company.Contact,
                company.SocialLinks,
                company.VerificationStatus.ToString(),
                followersCount,
                isFollowing,
                company.IsVerified || company.VerificationStatus == CompanyVerificationStatus.VERIFIED
            ));
        }

        return new PagedResult<CompanyDto>
        {
            Items = companyDtos,
            Meta = new PagingMeta
            {
                Page = page,
                PageSize = pageSize,
                Total = total
            }
        };
    }
}
