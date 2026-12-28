using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Identity;

namespace Involver.Authorization.Article
{
    /// <summary>
    /// 作者可以管理自己的文章與意見回饋；公告的發布者目前還要有文章管理角色，和發布公告的條件一致
    /// </summary>
    public class ArticleIsOwnerAuthorizationHandler
        : AuthorizationHandler<OperationAuthorizationRequirement, DataAccess.Models.ArticleModel.Article>
    {
        readonly UserManager<InvolverUser> _userManager;

        public ArticleIsOwnerAuthorizationHandler(UserManager<InvolverUser>
            userManager)
        {
            _userManager = userManager;
        }

        protected override Task
            HandleRequirementAsync(AuthorizationHandlerContext context,
                                   OperationAuthorizationRequirement requirement,
                                   DataAccess.Models.ArticleModel.Article resource)
        {
            if (context.User == null || resource == null)
            {
                return Task.CompletedTask;
            }

            // If not asking for CRUD permission, return.

            if (requirement.Name != Articles.CreateOperationName &&
                requirement.Name != Articles.ReadOperationName &&
                requirement.Name != Articles.UpdateOperationName &&
                requirement.Name != Articles.DeleteOperationName)
            {
                return Task.CompletedTask;
            }

            // 文章、公告與意見回饋的頁面共用這個 handler，所以在這裡依類型判斷；
            // 文章管理員由 ArticleAdministratorsAuthorizationHandler 放行
            if (resource.Type == ArticleType.Announcement
                && !context.User.IsInRole(Articles.ArticleManagersRole))
            {
                return Task.CompletedTask;
            }

            if (resource.ProfileID == _userManager.GetUserId(context.User))
            {
                context.Succeed(requirement);
            }

            return Task.CompletedTask;
        }
    }
}