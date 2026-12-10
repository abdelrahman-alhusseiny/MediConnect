using MediConnect.DataAccess.Repository.IRepository;
using MediConnect.Models.DTOs.PatientAppointment;
using MediConnect.Models.Models;
using MediConnect.Utilities.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Stripe;
using Stripe.Checkout;

namespace MediConnect.WebUI.Areas.Patient.Controllers
{
    [ApiExplorerSettings(GroupName = "v1")]
    [ApiController]
    [Authorize(Roles = SD.Role_Patient)]
    [Area("Patient")]
    [Route("api/[area]/[controller]")]
    public class AppointmentApiController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly string _webhookSecret;

        public AppointmentApiController(IUnitOfWork unitOfWork, UserManager<ApplicationUser> userManager, IWebHostEnvironment webHostEnvironment, IConfiguration configuration)
        {
            _unitOfWork = unitOfWork;
            _userManager = userManager;
            _webHostEnvironment = webHostEnvironment;
            _webhookSecret = configuration["Stripe:WebhookSecret"];
        }

        [HttpGet("GetAllAppointments")]
        public async Task<IActionResult> GetAllAppointments(
            [FromQuery] string searchString = "",
            [FromQuery] string dayOfWeek = "",
            [FromQuery] string currentSort = "",
            [FromQuery] int currentPage = 1)
        {
            var appUser = await _userManager.GetUserAsync(User);
            if (appUser == null)
            {
                return Unauthorized();
            }

            var patient = await _unitOfWork.Patient.GetFirstOrDefaultAsync(
                p => p.AppUserId == appUser.Id);
            if (patient == null)
            {
                return NotFound("Patient not found.");
            }

            int pageSize = 6;
            var (appointments, totalItems) =
                await _unitOfWork.Appointment.GetFilteredAppointmentsAsync(
                    patient.Id, null, searchString, null, dayOfWeek, currentSort, currentPage, pageSize,
                    new[] { SD.Status_Pending, SD.Status_Confirmed });

            var appointmentDtos = appointments.Select(a => new GetAllPatientAppointments
            {
                Id = a.Id,
                DepartmentName = a.Schedule.Clinic.Doctor.Department.Name,
                ClinicName = a.Schedule.Clinic.Name,
                ScheduleDayOfWeek = a.Schedule.DayOfWeek,
                AppointmentDate = a.AppointmentDate,
                AppointmentTime = a.AppointmentTime,
                Status = a.Status,
                IsPending = a.Status == SD.Status_Pending,
                IsPayable = a.Status == SD.Status_Confirmed
                        && a.PaymentMethod == SD.PaymentMethod_Online
                        && (a.Payment == null || a.Payment.PaymentStatus != SD.PaymentStatus_Paid)
            }).ToList();

            var response = new
            {
                CurrentPage = currentPage,
                PageSize = pageSize,
                TotalItems = totalItems,
                TotalPages = (int)Math.Ceiling(totalItems / (double)pageSize),
                Appointments = appointmentDtos
            };

            return Ok(response);
        }

        [HttpGet("GetAppointment/{id:int}")]
        public async Task<IActionResult> GetAppointment([FromRoute] int id)
        {
            var appointment = await _unitOfWork.Appointment.GetFirstOrDefaultAsync(
                a => a.Id == id,
                includeProperties: "Schedule.Clinic.Doctor.Department,Patient,Payment");

            if (appointment == null)
            {
                return NotFound("Appointment not found.");
            }

            string doctorDisplayImageUrl = !string.IsNullOrEmpty(appointment.Schedule.Clinic.Doctor.ImageUrl)
                ? appointment.Schedule.Clinic.Doctor.ImageUrl
                : appointment.Schedule.Clinic.Doctor.Gender?.ToLower() == "male"
                    ? "/images/doctors/default-doctor-male.png"
                    : "/images/doctors/default-doctor-female.png";

            int doctorAge = DateTime.Now.Year - appointment.Schedule.Clinic.Doctor.DateOfBirth.Year;
            if (DateTime.Now.Date < appointment.Schedule.Clinic.Doctor.DateOfBirth.AddYears(doctorAge).Date)
            {
                doctorAge--;
            }

            string patientDisplayImageUrl = !string.IsNullOrEmpty(appointment.PatientImageUrl)
                ? appointment.PatientImageUrl
                : appointment.PatientGender?.ToLower() == "male"
                    ? "/images/patients/default-patient-male.png"
                    : "/images/patients/default-patient-female.png";

            var dto = new GetPatientAppointment
            {
                Id = appointment.Id,

                DoctorDisplayImageUrl = doctorDisplayImageUrl,
                DoctorName = appointment.Schedule.Clinic.Doctor.FullName,
                DoctorAge = doctorAge,
                DepartmentName = appointment.Schedule.Clinic.Doctor.Department.Name,
                DoctorAboutMe = appointment.Schedule.Clinic.Doctor.AboutMe,

                ClinicName = appointment.Schedule.Clinic.Name,
                ClinicAddress = appointment.Schedule.Clinic.Address,
                ClinicPhoneNumber = appointment.Schedule.Clinic.PhoneNumber,
                ConsultationPrice = appointment.Schedule.Clinic.ConsultationPrice,

                ScheduleDayOfWeek = appointment.Schedule.DayOfWeek,
                AppointmentDate = appointment.AppointmentDate,
                AppointmentTime = appointment.AppointmentTime,
                AppointmentDuration = appointment.Schedule.AppointmentDuration,
                ScheduleNotes = string.IsNullOrEmpty(appointment.Schedule.Notes) ? "No notes added" : appointment.Schedule.Notes,
                Status = appointment.Status,
                CreatedAt = appointment.CreatedAt,

                PatientDisplayImageUrl = patientDisplayImageUrl,
                PatientName = appointment.PatientName,
                PatientPhoneNumber = appointment.PatientPhoneNumber,
                PatientAddress = appointment.PatientAddress,
                PatientGender = appointment.PatientGender,
                PatientAge = appointment.PatientAge,

                ReasonForVisit = appointment.ReasonForVisit,
                PaymentMethod = appointment.PaymentMethod,

                IsPending = appointment.Status == SD.Status_Pending,
                IsPayable = appointment.Status == SD.Status_Confirmed
                    && appointment.PaymentMethod == SD.PaymentMethod_Online
                    && (appointment.Payment == null || appointment.Payment.PaymentStatus != SD.PaymentStatus_Paid),
                PaymentStatus = appointment.Payment != null && appointment.Payment.PaymentStatus == SD.PaymentStatus_Paid
                    ? SD.PaymentStatus_Paid
                    : SD.PaymentStatus_Unpaid
            };

            return Ok(dto);
        }

        [HttpPut("EditAppointment/{id:int}")]
        public async Task<IActionResult> EditAppointment([FromRoute] int id, [FromForm] EditPatientAppointmentDto dto)
        {
            var appointment = await _unitOfWork.Appointment.GetFirstOrDefaultAsync(
                a => a.Id == id, includeProperties: "Schedule.Clinic.Doctor");
            if (appointment == null)
            {
                return NotFound("Appointment not found.");
            }

            if (appointment.Status != SD.Status_Pending)
            {
                return BadRequest(new { message = "Only pending appointments can be edited." });
            }

            if (dto.ImageFile != null)
            {
                var allowedExtensions = new[] { ".jpg", ".jpeg", ".png" };
                string extension = Path.GetExtension(dto.ImageFile.FileName).ToLower();

                if (!allowedExtensions.Contains(extension))
                    return BadRequest("Only jpg, jpeg, png images are allowed");

                if (dto.ImageFile.Length > 2 * 1024 * 1024)
                    return BadRequest("Image size must be less than 2MB");

                string wwwRootPath = _webHostEnvironment.WebRootPath;
                string uploadPath = Path.Combine(wwwRootPath, "images", "appointments");

                if (!Directory.Exists(uploadPath))
                {
                    Directory.CreateDirectory(uploadPath);
                }

                if (!string.IsNullOrEmpty(appointment.PatientImageUrl))
                {
                    string oldImagePath = Path.Combine(wwwRootPath, appointment.PatientImageUrl.TrimStart('/'));
                    if (System.IO.File.Exists(oldImagePath))
                    {
                        System.IO.File.Delete(oldImagePath);
                    }
                }

                string fileName = Guid.NewGuid().ToString("N");
                string fullPath = Path.Combine(uploadPath, fileName + extension);

                using (var fileStream = new FileStream(fullPath, FileMode.Create))
                {
                    await dto.ImageFile.CopyToAsync(fileStream);
                }

                appointment.PatientImageUrl = "/images/appointments/" + fileName + extension;
            }

            appointment.PatientName = dto.PatientName;
            appointment.PatientPhoneNumber = dto.PatientPhoneNumber;
            appointment.PatientAddress = dto.PatientAddress;
            appointment.PatientGender = dto.PatientGender;
            appointment.PatientAge = dto.PatientAge;
            appointment.ReasonForVisit = dto.ReasonForVisit;
            appointment.PaymentMethod = dto.PaymentMethod;

            await _unitOfWork.Appointment.UpdateAsync(appointment);
            await _unitOfWork.SaveAsync();

            var notification = new Notification
            {
                Title = "Appointment Updated",
                Message = $"Your appointment on {appointment.AppointmentDate:dddd, dd MMM yyyy} at {appointment.AppointmentTime} has been updated successfully.",
                Type = SD.Type_Appointment,
                Status = SD.Status_Unreaded,
                PatientId = appointment.PatientId,
            };

            await _unitOfWork.Notification.AddAsync(notification);
            await _unitOfWork.SaveAsync();

            return Ok(new
            {
                Success = true,
                Message = "Appointment updated successfully.",
                AppointmentId = appointment.Id
            });
        }

        [HttpDelete("DeletePatientImage/{id:int}")]
        public async Task<IActionResult> DeletePatientImage([FromRoute] int id)
        {
            var appointment = await _unitOfWork.Appointment.GetFirstOrDefaultAsync(a => a.Id == id);
            if (appointment == null)
            {
                return NotFound("Appointment not found.");
            }

            if (appointment.Status != SD.Status_Pending)
            {
                return BadRequest(new { message = "Only pending appointments can be edited." });
            }

            if (!string.IsNullOrEmpty(appointment.PatientImageUrl))
            {
                string wwwRootPath = _webHostEnvironment.WebRootPath;
                string oldImagePath = Path.Combine(wwwRootPath, appointment.PatientImageUrl.TrimStart('/'));

                if (System.IO.File.Exists(oldImagePath))
                {
                    System.IO.File.Delete(oldImagePath);
                }

                appointment.PatientImageUrl = null;
                await _unitOfWork.Appointment.UpdateAsync(appointment);
                await _unitOfWork.SaveAsync();

                return Ok(new
                {
                    Success = true,
                    Message = "Image deleted successfully.",
                    AppointmentId = appointment.Id
                });
            }

            return BadRequest(new
            {
                Success = false,
                Message = "No image found to delete.",
                AppointmentId = appointment.Id
            });
        }

        [HttpPost("CancelAppointment/{id:int}")]
        public async Task<IActionResult> CancelAppointment([FromRoute] int id)
        {
            var appointment = await _unitOfWork.Appointment.GetFirstOrDefaultAsync(
                a => a.Id == id, includeProperties: "Schedule.Clinic.Doctor");

            if (appointment == null)
            {
                return NotFound(new
                {
                    Success = false,
                    Message = "Appointment not found."
                });
            }

            if (appointment.Status != SD.Status_Pending)
            {
                return BadRequest(new { message = "Only pending appointments can be cancelled." });
            }

            appointment.Status = SD.Status_Cancelled;
            await _unitOfWork.Appointment.UpdateAsync(appointment);
            await _unitOfWork.SaveAsync();

            var notification = new Notification
            {
                Title = "Appointment Cancelled",
                Message = $"Your appointment with Dr. {appointment.Schedule.Clinic.Doctor.FullName} at {appointment.Schedule.Clinic.Name} on {appointment.AppointmentDate:dddd, dd MMM yyyy} at {appointment.AppointmentTime} has been cancelled.",
                Type = SD.Type_Appointment,
                Status = SD.Status_Unreaded,
                PatientId = appointment.PatientId,
            };

            await _unitOfWork.Notification.AddAsync(notification);
            await _unitOfWork.SaveAsync();

            return Ok(new
            {
                Success = true,
                Message = "Appointment cancelled successfully.",
                AppointmentId = appointment.Id
            });
        }

        [HttpPost("SubmitAppointmentPayment/{appointmentId:int}")]
        public async Task<IActionResult> SubmitAppointmentPayment(
    [FromRoute] int appointmentId)
        {
            var appointment =
                await _unitOfWork.Appointment.GetFirstOrDefaultAsync(
                    a => a.Id == appointmentId,
                    includeProperties: "Schedule.Clinic");

            if (appointment == null)
            {
                return NotFound(new
                {
                    Success = false,
                    Message = "Appointment not found."
                });
            }

            if (appointment.Status != SD.Status_Confirmed)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = "Only confirmed appointments can be paid."
                });
            }

            if (appointment.PaymentMethod != SD.PaymentMethod_Online)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = "This appointment is not configured for online payment."
                });
            }

            var existingPayment =
                await _unitOfWork.Payment.GetFirstOrDefaultAsync(
                    p => p.AppointmentId == appointment.Id);

            if (existingPayment != null &&
                existingPayment.PaymentStatus == SD.PaymentStatus_Paid)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = "This appointment has already been paid."
                });
            }

            if (existingPayment == null)
            {
                await _unitOfWork.Payment.AddAsync(
                    new Payment
                    {
                        AppointmentId = appointment.Id,
                        PaymentStatus = SD.PaymentStatus_Pending
                    });

                await _unitOfWork.SaveAsync();
            }

            return Ok(new
            {
                Success = true,
                Message = "Payment initialized successfully.",
                AppointmentId = appointment.Id
            });
        }

        [HttpPost("ProcessPayment/{appointmentId:int}")]
        public async Task<IActionResult> ProcessPayment(
    [FromRoute] int appointmentId)
        {
            var appointment =
                await _unitOfWork.Appointment.GetFirstOrDefaultAsync(
                    a => a.Id == appointmentId,
                    includeProperties:
                    "Schedule.Clinic.Doctor,Patient.AppUser,Payment");

            if (appointment == null)
            {
                return NotFound(new
                {
                    Success = false,
                    Message = "Appointment not found."
                });
            }

            try
            {
                //var domain =
                //    $"{Request.Scheme}://{Request.Host}/";

                var options = new SessionCreateOptions
                {
                    Mode = "payment",

                    // Previous Code 
                    SuccessUrl = $"http://localhost:5173/patient/appointments/{appointment.Id}/payment?payment=success&session_id={{CHECKOUT_SESSION_ID}}",
                    CancelUrl = $"http://localhost:5173/patient/appointments/{appointment.Id}/payment?payment=cancel",

                    CustomerEmail =
                        appointment.Patient?.AppUser?.Email,

                    Metadata =
                        new Dictionary<string, string>
                        {
                    { "AppointmentId", appointment.Id.ToString() }
                        },

                    LineItems =
                        new List<SessionLineItemOptions>
                        {
                    new SessionLineItemOptions
                    {
                        Quantity = 1,
                        PriceData =
                            new SessionLineItemPriceDataOptions
                            {
                                UnitAmount =
                                    (long)(appointment.Schedule
                                    .Clinic
                                    .ConsultationPrice * 100),

                                Currency = "egp",

                                ProductData =
                                    new SessionLineItemPriceDataProductDataOptions
                                    {
                                        Name =
                                            $"Consultation with Dr. {appointment.Schedule.Clinic.Doctor.FullName}"
                                    }
                            }
                    }
                        },

                    PhoneNumberCollection =
                        new SessionPhoneNumberCollectionOptions
                        {
                            Enabled = true
                        }
                };

                var service = new SessionService();

                var session =
                    await service.CreateAsync(options);

                appointment.Payment.SessionId =
                    session.Id;

                await _unitOfWork.Payment.UpdateAsync(
                    appointment.Payment);

                await _unitOfWork.SaveAsync();

                return Ok(new
                {
                    Success = true,
                    AppointmentId = appointment.Id,
                    SessionId = session.Id,
                    CheckoutUrl = session.Url
                });
            }
            catch (StripeException ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [AllowAnonymous]
        [HttpPost("Webhook")]
        public async Task<IActionResult> Webhook()
        {
            var json =
                await new StreamReader(
                    HttpContext.Request.Body)
                    .ReadToEndAsync();

            var stripeSignature =
                HttpContext.Request.Headers["Stripe-Signature"];

            try
            {
                var stripeEvent =
                    EventUtility.ConstructEvent(
                        json,
                        stripeSignature,
                        _webhookSecret,
                        throwOnApiVersionMismatch: false);

                if (stripeEvent.Type == SD.CheckoutSessionCompleted)
                {
                    var session =
                        stripeEvent.Data.Object as Session;

                    if (session == null)
                    {
                        return BadRequest();
                    }

                    if (!int.TryParse(
                        session.Metadata["AppointmentId"],
                        out var appointmentId))
                    {
                        return BadRequest();
                    }

                    var appointment =
                        await _unitOfWork.Appointment
                        .GetFirstOrDefaultAsync(
                            a => a.Id == appointmentId,
                            includeProperties:
                            "Schedule.Clinic.Doctor,Patient,Payment");

                    if (appointment == null)
                    {
                        return NotFound();
                    }

                    appointment.Payment.PaymentIntentId =
                        session.PaymentIntentId;

                    appointment.Payment.PaymentStatus =
                        session.PaymentStatus == "paid"
                            ? SD.PaymentStatus_Paid
                            : SD.PaymentStatus_Failed;

                    if (session.PaymentStatus == "paid")
                    {
                        await _unitOfWork.Notification.AddAsync(
                            new Notification
                            {
                                Title = "Payment Successful",
                                Message =
                                    $"Your payment for the appointment with Dr. {appointment.Schedule.Clinic.Doctor.FullName} has been completed successfully.",
                                Type = SD.Type_Payment,
                                Status = SD.Status_Unreaded,
                                PatientId = appointment.PatientId
                            });

                        await _unitOfWork.Notification.AddAsync(
                            new Notification
                            {
                                Title = "Patient Payment Completed",
                                Message =
                                    $"{appointment.Patient.FullName} has completed payment for the appointment.",
                                Type = SD.Type_Payment,
                                Status = SD.Status_Unreaded,
                                DoctorId =
                                    appointment.Schedule.Clinic.DoctorId
                            });
                    }

                    await _unitOfWork.Payment.UpdateAsync(
                        appointment.Payment);

                    await _unitOfWork.SaveAsync();
                }

                return Ok();
            }
            catch (StripeException ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpGet("ConfirmPayment/{appointmentId:int}")]
        public async Task<IActionResult> ConfirmPayment(
    [FromRoute] int appointmentId)
        {
            var appointment =
                await _unitOfWork.Appointment.GetFirstOrDefaultAsync(
                    a => a.Id == appointmentId,
                    includeProperties: "Payment");

            if (appointment == null)
            {
                return NotFound(new
                {
                    Success = false,
                    Message = "Appointment not found."
                });
            }

            return Ok(new
            {
                Success =
                    appointment.Payment?.PaymentStatus
                        == SD.PaymentStatus_Paid,

                AppointmentId = appointment.Id,

                PaymentStatus =
                    appointment.Payment?.PaymentStatus,

                Message =
                    appointment.Payment?.PaymentStatus
                        == SD.PaymentStatus_Paid
                    ? "Payment completed successfully."
                    : "Payment is pending or failed."
            });
        }
    }
}
