using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MediConnect.Models.DTOs.PatientBooking
{
    public class BookAppointmentDto
    {
        public string ReasonForVisit { get; set; }
        public string PaymentMethod { get; set; }
    }
}
