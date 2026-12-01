using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MediConnect.Models.DTOs.DoctorClinic
{
    public class GetClinicDto
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Address { get; set; }
        public string PhoneNumber { get; set; }
        public decimal ConsultationPrice { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
