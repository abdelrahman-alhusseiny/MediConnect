using MediConnect.DataAccess.Repository.IRepository;
using MediConnect.Models.Models;
using MediConnect.Utilities.Utilities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace MediConnect.WebUI.ViewComponents
{
    public class NotificationCountViewComponent : ViewComponent
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IUnitOfWork _unitOfWork;

        public NotificationCountViewComponent(
            UserManager<ApplicationUser> userManager,
            IUnitOfWork unitOfWork)
        {
            _userManager = userManager;
            _unitOfWork = unitOfWork;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            var appUser =
                await _userManager.GetUserAsync(HttpContext.User);

            if (appUser == null)
            {
                return View(0);
            }

            int count = 0;

            if (HttpContext.User.IsInRole(SD.Role_Patient))
            {
                var patient = await _unitOfWork.Patient.GetFirstOrDefaultAsync(p => p.AppUserId == appUser.Id);

                if (patient != null)
                {
                    var notifications = await _unitOfWork.Notification.GetAllAsync(n => n.PatientId == patient.Id && n.Status == SD.Status_Unreaded);
                    count = notifications.Count();
                }
            }
            else if (HttpContext.User.IsInRole(SD.Role_Doctor))
            {
                var doctor = await _unitOfWork.Doctor.GetFirstOrDefaultAsync(d => d.AppUserId == appUser.Id);

                if (doctor != null)
                {
                    var notifications = await _unitOfWork.Notification.GetAllAsync(n => n.DoctorId == doctor.Id && n.Status == SD.Status_Unreaded);
                    count = notifications.Count();
                }
            }

            return View(count);
        }
    }
}
